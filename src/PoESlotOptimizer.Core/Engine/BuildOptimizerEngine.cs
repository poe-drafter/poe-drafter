using System.Diagnostics;
using PoESlotOptimizer.Core.Algebra;
using PoESlotOptimizer.Core.Models;
using PoESlotOptimizer.Core.PoB;

namespace PoESlotOptimizer.Core.Engine;

/// <summary>
/// Deep Single-Build Perturbation Optimizer:
/// Takes any concrete character loaded into PoB (via PoB import code, pobb.in URL, or 1-click handoff
/// from Build Finder) and searches economy- &amp; regret-budgeted perturbations across every UNLOCKED chip:
///   1. Support Gem swaps &amp; Awakened gem upgrades (priced live from poe.ninja)
///   2. Unlocked Gear Slot unique swaps + coupled 2-slot unique pairs
///   3. 0-Regret Amulet Anoint swaps directly on the character's equipped Amulet
///   4. Regret-budgeted Mastery swaps (1 Regret) &amp; connectivity-preserving Passive Tree respecs
///   5. Orthogonal Utility additions (Mark on Hit, Arcanist Brand + Hex, CWDT Guard)
/// Every suggestion is verified directly in Path of Building Community LuaJIT and can be cumulatively
/// stacked &amp; exported back as a shareable PoB import code.
/// </summary>
public sealed class BuildOptimizerEngine
{
    private readonly PoBWorkerPool _pob;
    private readonly SurrogatePosterior? _posterior;
    private ModFeatureTable? _modFeatures;
    private PassiveTreeSolver? _treeSolver;
    private Dictionary<int, (string Name, string Type)>? _nodeLookup;
    private Dictionary<int, (string MasteryName, string Description)>? _masteryEffectLookup;
    private readonly SemaphoreSlim _initLock = new(1, 1);

    public StatCouplingCategory? AlgebraicCategory { get; set; }

    public BuildOptimizerEngine(PoBWorkerPool pobPool, SurrogatePosterior? sharedPosterior = null, StatCouplingCategory? algebraicCategory = null)
    {
        _pob = pobPool;
        _posterior = sharedPosterior;
        AlgebraicCategory = algebraicCategory;
    }

    private async Task EnsureMatricesAsync(CancellationToken ct)
    {
        if (_modFeatures is not null && _treeSolver is not null) return;
        await _initLock.WaitAsync(ct);
        try
        {
            _modFeatures ??= await _pob.ExportModFeaturesAsync(ct);
            if (_treeSolver is null)
            {
                var treeData = await _pob.ExportTreeDataAsync(ct);
                _treeSolver = new PassiveTreeSolver(treeData);
                _nodeLookup = treeData.Nodes
                    .GroupBy(n => n.Id)
                    .ToDictionary(g => g.Key, g => (g.First().Name, g.First().Type));
                var mMap = new Dictionary<int, (string MasteryName, string Description)>();
                foreach (var m in treeData.Masteries)
                {
                    foreach (var eff in m.Effects)
                    {
                        if (!mMap.ContainsKey(eff.EffectId))
                            mMap[eff.EffectId] = (m.Name, eff.Description);
                    }
                }
                _masteryEffectLookup = mMap;
            }
        }
        finally
        {
            _initLock.Release();
        }
    }

    /// <summary>
    /// Resolves a passive tree node ID to its human-readable PoB name and whether it is a Notable/Keystone.
    /// </summary>
    public (string Name, bool IsNotableOrKeystone) ResolveTreeNode(int nodeId)
    {
        if (_nodeLookup is not null && _nodeLookup.TryGetValue(nodeId, out var entry))
        {
            bool isMajor = entry.Type.Equals("Notable", StringComparison.OrdinalIgnoreCase)
                || entry.Type.Equals("Keystone", StringComparison.OrdinalIgnoreCase);
            return (string.IsNullOrWhiteSpace(entry.Name) ? $"Node #{nodeId}" : entry.Name, isMajor);
        }
        return ($"Node #{nodeId}", false);
    }

    /// <summary>
    /// Resolves a PoB mastery effect ID to its mastery category name and concise mod text.
    /// </summary>
    public (string MasteryName, string Description) ResolveMasteryEffect(int effectId)
    {
        if (_masteryEffectLookup is not null && _masteryEffectLookup.TryGetValue(effectId, out var entry))
            return (entry.MasteryName, string.IsNullOrWhiteSpace(entry.Description) ? $"Effect #{effectId}" : entry.Description);
        return ("Mastery", $"Effect #{effectId}");
    }

    /// <summary>
    /// Builds the pre-filled Lock/Unlock toggle chip list directly from a loaded PoB character.
    /// Every chip starts Locked (solid PoE color); clicking dims/unlocks it for perturbation.
    /// </summary>
    public static List<OptimizerToggleChip> BuildToggleChipsForCharacter(ImportedCharacterInfo info)
    {
        var chips = new List<OptimizerToggleChip>();

        // 1. Equipped Gear Slots (10 standard slots)
        var bySlot = info.EquippedItems.ToDictionary(x => x.Slot, StringComparer.OrdinalIgnoreCase);
        string[] slotOrder = ["Weapon 1", "Weapon 2", "Helmet", "Body Armour", "Gloves", "Boots", "Belt", "Amulet", "Ring 1", "Ring 2"];
        foreach (var slot in slotOrder)
        {
            if (slot == "Weapon 2" && info.UseTwoHandBaseline && !info.WeaponBaseCategory.Contains("Bow", StringComparison.OrdinalIgnoreCase))
                continue;

            bool hasItem = bySlot.TryGetValue(slot, out var eq);
            bool isUnique = hasItem && eq!.Rarity.Equals("UNIQUE", StringComparison.OrdinalIgnoreCase);
            string label = hasItem && !string.IsNullOrWhiteSpace(eq!.Name) ? eq.Name : $"(Empty {slot})";
            string sub = slot;
            string detail = hasItem ? $"{slot}: {eq!.Name} ({eq.BaseType}, {eq.Rarity})" : $"{slot}: Empty slot";

            chips.Add(new OptimizerToggleChip
            {
                Category = OptimizerChipCategory.Gear,
                ColorKind = isUnique ? ArchetypeChipKind.Unique : ArchetypeChipKind.DefenseShell,
                Key = slot,
                DisplayLabel = label,
                SubLabel = sub,
                Detail = detail,
                IsLocked = true
            });
        }

        // 2. Main Active Skill Gem + Support Gems
        if (!string.IsNullOrWhiteSpace(info.MainSkillName))
        {
            chips.Add(new OptimizerToggleChip
            {
                Category = OptimizerChipCategory.ActiveSkill,
                ColorKind = ArchetypeChipKind.Skill,
                Key = "ActiveSkill",
                DisplayLabel = info.MainSkillName,
                SubLabel = "Main",
                Detail = $"Main active skill gem in {info.MainSkillSlot}: {info.MainSkillName}. Unlock to test compatible active skill & Transfigured gem swaps.",
                SupportIndex = -1,
                IsLocked = true
            });
        }

        for (int i = 0; i < info.MainSupportNames.Count; i++)
        {
            string sup = info.MainSupportNames[i];
            chips.Add(new OptimizerToggleChip
            {
                Category = OptimizerChipCategory.Support,
                ColorKind = ArchetypeChipKind.Skill,
                Key = $"Support:{i}",
                DisplayLabel = sup,
                SubLabel = "",
                Detail = $"Main skill support gem in {info.MainSkillSlot}: {sup}",
                SupportIndex = i,
                IsLocked = true
            });
        }

        // 3. Passive Tree, Amulet Anoint, Keystones & Utility
        chips.Add(new OptimizerToggleChip
        {
            Category = OptimizerChipCategory.Tree,
            ColorKind = ArchetypeChipKind.Keystone,
            Key = "Tree",
            DisplayLabel = $"Passive Tree ({info.AllocatedNodes} pts)",
            SubLabel = info.AscendancyOrClass,
            Detail = "Unlock to search regret-budgeted branch respecs & mastery swaps on your real tree.",
            IsLocked = true
        });

        chips.Add(new OptimizerToggleChip
        {
            Category = OptimizerChipCategory.Anoint,
            ColorKind = ArchetypeChipKind.Ascendancy,
            Key = "Anoint",
            DisplayLabel = string.IsNullOrWhiteSpace(info.AnointNotable) ? "Anoint: (None)" : $"Anoint: {info.AnointNotable}",
            SubLabel = "0 Regrets",
            Detail = "Unlock to test top DPS & reservation Amulet Anoints on your equipped Amulet.",
            IsLocked = true
        });

        foreach (var ks in info.AllocatedKeystones.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            chips.Add(new OptimizerToggleChip
            {
                Category = OptimizerChipCategory.Keystone,
                ColorKind = ArchetypeChipKind.Keystone,
                Key = ks,
                DisplayLabel = ks,
                SubLabel = "Keystone",
                Detail = $"Locked Keystones are strictly protected from being refunded during tree respecs.",
                IsLocked = true
            });
        }

        chips.Add(new OptimizerToggleChip
        {
            Category = OptimizerChipCategory.Utility,
            ColorKind = ArchetypeChipKind.DeliveryLoop,
            Key = "Utility",
            DisplayLabel = "Marks / Curses / Guard",
            SubLabel = "Utility",
            Detail = "Unlock to test adding Mark on Hit, Arcanist Brand + Curse, or CWDT Guard if mana allows.",
            IsLocked = true
        });

        return chips;
    }

    public async Task<PoBEvalResult> EvaluateCurrentCharacterAsync(
        ImportedCharacterInfo character,
        PoBConfigState pobConfig,
        CancellationToken ct = default)
    {
        var req = CreateBaseRequest(character, pobConfig);
        return await _pob.EvaluateAsync(req, ct);
    }

    public async Task<BuildOptimizationRunResult> FindUpgradesAsync(
        ImportedCharacterInfo character,
        PoBCatalog catalog,
        EconomySnapshot? economy,
        IReadOnlyList<OptimizerToggleChip> chips,
        BuildOptimizerOptions options,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        double divRate = economy?.DivineChaosRate ?? 150.0;
        double maxBudget = options.UseMaxBudget ? Math.Max(10.0, options.MaxBudgetChaos) : 100_000.0;

        progress?.Report("[8%] Evaluating baseline character...");
        var baseReq = CreateBaseRequest(character, options.PoBConfig);
        var baseEval = await _pob.EvaluateAsync(baseReq, ct);
        if (!baseEval.Success || baseEval.CombinedDps <= 0)
        {
            string errMsg = !baseEval.Success
                ? $"PoB baseline evaluation failed for '{character.MainSkillName}': {baseEval.Error ?? "unknown error"}."
                : $"PoB reported 0 DPS for '{character.MainSkillName}' — check active skill selection or PoB Configuration.";
            return new BuildOptimizationRunResult
            {
                BaselineEval = baseEval,
                Suggestions = new(),
                EvaluatedCandidates = 1,
                DiagnosticNote = errMsg,
                ElapsedSeconds = sw.Elapsed.TotalSeconds
            };
        }

        await EnsureMatricesAsync(ct);
        var features = _modFeatures!;
        var treeSolver = _treeSolver!;

        var skill = catalog.ActiveSkills.FirstOrDefault(s =>
            s.Name.Equals(character.MainSkillName, StringComparison.OrdinalIgnoreCase))
            ?? new ActiveSkillInfo { Name = character.MainSkillName, IsAttack = !string.Equals(character.WeaponBaseCategory, "None", StringComparison.OrdinalIgnoreCase) && !string.Equals(character.WeaponBaseCategory, "Spell", StringComparison.OrdinalIgnoreCase), IsSpell = true };

        string profWep = string.IsNullOrWhiteSpace(character.WeaponBaseCategory) || character.WeaponBaseCategory == "None"
            ? (skill.IsAttack ? "One Handed Sword" : "Spell")
            : character.WeaponBaseCategory;

        var profile = await _pob.GetSkillBaseProfileAsync(
            skill.Name, profWep, character.UseTwoHandBaseline, baseReq.Baseline,
            [], options.ExcludeAwakenedGems, true, ct)
            ?? new SkillBaseProfile { SkillName = skill.Name, BaseCombinedDps = (float)baseEval.CombinedDps, IsAttack = skill.IsAttack, IsSpell = skill.IsSpell };

        // Law 1: Build exact Character-Conditioned BilinearStatProfile S(x), ConditionTokens & EvalContextState C(x) from the imported character's REAL live PoB stats!
        var (charStatProfile, charConditions) = BuildCharacterBilinearState(character, baseEval, profile, options.PoBConfig);
        bool charIsCi = (charConditions & ConditionTokens.IsCI) != 0;
        bool charIsDw = (charConditions & ConditionTokens.IsDualWield) != 0;
        string charOffhand = profWep.Contains("Bow", StringComparison.OrdinalIgnoreCase)
            ? "Quiver"
            : (character.UseTwoHandBaseline ? "None" : (charIsDw ? "DualWield" : "Shield"));
        var charContext = EvalContextState.FromSkillAndTopology(
            profile, profWep, character.UseTwoHandBaseline, charOffhand,
            gearTier: 2, isCi: charIsCi, statsOverride: charStatProfile, extraConditions: charConditions);
        var domain = features.BuildSkillDomain(profile, charStatProfile, charConditions, gearTier: 2, context: charContext);
        bool hasEldritchBattery = character.AllocatedKeystones.Contains("Eldritch Battery", StringComparer.OrdinalIgnoreCase)
            || baseEval.EsCost > 0.5;
        progress?.Report("[18%] Screening unlocked gear, gems, anoint, tree, and utility...");
        var supportLookup = catalog.SupportGems
            .GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // Partition chips into unlocked perturbation targets
        var unlockedGearSlots = chips
            .Where(c => c.Category == OptimizerChipCategory.Gear && c.IsUnlocked)
            .Select(c => c.Key)
            .ToList();
        bool activeSkillUnlocked = chips.Any(c => c.Category == OptimizerChipCategory.ActiveSkill && c.IsUnlocked)
            && !skill.IsItemGranted;
        var unlockedSupportChips = chips
            .Where(c => c.Category == OptimizerChipCategory.Support && c.IsUnlocked && c.SupportIndex >= 0 && c.SupportIndex < character.MainSupportNames.Count)
            .ToList();
        bool anointUnlocked = chips.Any(c => c.Category == OptimizerChipCategory.Anoint && c.IsUnlocked);
        bool treeUnlocked = chips.Any(c => c.Category == OptimizerChipCategory.Tree && c.IsUnlocked) && options.RegretBudget > 0;
        bool utilityUnlocked = chips.Any(c => c.Category == OptimizerChipCategory.Utility && c.IsUnlocked);
        var lockedKeystones = chips
            .Where(c => c.Category == OptimizerChipCategory.Keystone && c.IsLocked)
            .Select(c => c.Key)
            .ToList();

        var pending = new List<(BuildPerturbation Template, PoBEvalRequest Req)>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void QueueCandidate(BuildPerturbation template, PoBEvalRequest req)
        {
            if (seenIds.Add(template.Id))
                pending.Add((template, req));
        }

        // ------------------------------------------------------------------
        // 0. ACTIVE SKILL GEM & TRANSFIGURED SWAPS (Unlocked Main Skill Chip)
        // ------------------------------------------------------------------
        var activeSkillCandidates = new List<ActiveSkillInfo>();
        if (activeSkillUnlocked)
        {
            progress?.Report("Screening compatible active skill & Transfigured gem swaps...");
            activeSkillCandidates = SelectCompatibleActiveSkillCandidates(character, skill, catalog.ActiveSkills, maxBudget, maxCount: 24);
            string curStem = GetBaseSkillStem(skill.Name);
            foreach (var candSkill in activeSkillCandidates)
            {
                bool isTransfigured = candSkill.Name.Contains(" of ", StringComparison.OrdinalIgnoreCase);
                bool sameFamily = GetBaseSkillStem(candSkill.Name).Equals(curStem, StringComparison.OrdinalIgnoreCase);
                double gemPrice = EstimateActiveSkillChaosPrice(candSkill);

                var req = CreateBaseRequest(character, options.PoBConfig);
                req.SkillGemName = candSkill.Name;
                req.MainActiveSkillIndex = 1;
                req.MainSkillStageCount = 0;
                req.MainSkillCount = 1;

                QueueCandidate(new BuildPerturbation
                {
                    Id = $"skill:{candSkill.Name}",
                    Kind = PerturbationKind.ActiveSkillSwap,
                    ColorKind = ArchetypeChipKind.Skill,
                    CategoryBadge = sameFamily && isTransfigured ? "Transfigured" : "Active Skill",
                    ConflictGroup = "ActiveSkill",
                    Title = $"{character.MainSkillName} → {candSkill.Name}",
                    Detail = sameFamily
                        ? $"Transfigured / sister variant drop-in for {character.MainSkillName} in {character.MainSkillSlot}."
                        : $"Weapon- & archetype-compatible active skill swap in {character.MainSkillSlot} ({candSkill.Archetype}).",
                    ChaosCost = gemPrice,
                    DivineCost = gemPrice / Math.Max(1.0, divRate),
                    NewActiveSkillName = candSkill.Name
                }, req);
            }
        }

        // ------------------------------------------------------------------
        // 1. SUPPORT GEM SWAPS & AWAKENED UPGRADES (Unlocked Support Chips)
        // ------------------------------------------------------------------
        if (unlockedSupportChips.Count > 0 && character.MainSupportNames.Count > 0)
        {
            progress?.Report("Screening support gem & Awakened upgrades...");
            var curSups = character.MainSupportNames.ToList();
            var curSupSet = new HashSet<string>(curSups, StringComparer.OrdinalIgnoreCase);

            // Rank top compatible alternative supports via ModFeatureDomain
            var rankedAlts = profile.CompatibleSupports
                .Where(sn => !curSupSet.Contains(sn) && domain.SupportFeatures.ContainsKey(sn))
                .Where(sn => !options.ExcludeAwakenedGems || !sn.StartsWith("Awakened ", StringComparison.OrdinalIgnoreCase))
                .Select(sn =>
                {
                    var sv = domain.SupportFeatures[sn];
                    double price = supportLookup.TryGetValue(sn, out var si) ? si.ChaosPrice : 2.0;
                    var (est, _) = MatrixBuildScreener.EvaluateVector(profile, in sv, baseReq.Baseline, 0, 0);
                    return (Name: sn, Price: price, Score: est);
                })
                .Where(x => x.Price <= maxBudget)
                .OrderByDescending(x => x.Score)
                .ToList();

            foreach (var supChip in unlockedSupportChips)
            {
                int idx = supChip.SupportIndex;
                string curName = curSups[idx];
                string normCur = curName.EndsWith(" Support", StringComparison.OrdinalIgnoreCase) ? curName[..^8].Trim() : curName;

                // 1a. Direct Awakened upgrade for this support!
                if (!options.ExcludeAwakenedGems && !normCur.StartsWith("Awakened ", StringComparison.OrdinalIgnoreCase))
                {
                    var awak = catalog.SupportGems.FirstOrDefault(g =>
                        g.IsAwakened
                        && (g.Name.Equals("Awakened " + normCur, StringComparison.OrdinalIgnoreCase)
                            || g.Name.Equals("Awakened " + curName, StringComparison.OrdinalIgnoreCase)));
                    if (awak is not null && !curSupSet.Contains(awak.Name) && awak.ChaosPrice <= maxBudget)
                    {
                        var nextSups = new List<string>(curSups) { [idx] = awak.Name };
                        var req = CreateBaseRequest(character, options.PoBConfig);
                        req.SupportGemNames = nextSups;
                        QueueCandidate(new BuildPerturbation
                        {
                            Id = $"awak:{idx}:{awak.Name}",
                            Kind = PerturbationKind.AwakenedGem,
                            ColorKind = ArchetypeChipKind.Skill,
                            CategoryBadge = "Awakened Gem",
                            ConflictGroup = $"Support:{idx}",
                            Title = $"Upgrade {curName} → {awak.Name}",
                            Detail = $"Direct Awakened support upgrade in {character.MainSkillSlot}.",
                            ChaosCost = awak.ChaosPrice,
                            DivineCost = awak.ChaosPrice / Math.Max(1.0, divRate),
                            NewSupportNames = nextSups
                        }, req);
                    }
                }

                // 1b. Top 4 alternative supports (1-for-1 swap)
                foreach (var alt in rankedAlts.Take(5))
                {
                    var nextSups = new List<string>(curSups) { [idx] = alt.Name };
                    var req = CreateBaseRequest(character, options.PoBConfig);
                    req.SupportGemNames = nextSups;
                    QueueCandidate(new BuildPerturbation
                    {
                        Id = $"sup:{idx}:{alt.Name}",
                        Kind = PerturbationKind.SupportSwap,
                        ColorKind = ArchetypeChipKind.Skill,
                        CategoryBadge = "Support Gem",
                        ConflictGroup = $"Support:{idx}",
                        Title = $"Swap {curName} → {alt.Name}",
                        Detail = $"Replaces link {idx + 2} ({curName}) in {character.MainSkillSlot}.",
                        ChaosCost = Math.Max(1.0, alt.Price),
                        DivineCost = Math.Max(1.0, alt.Price) / Math.Max(1.0, divRate),
                        NewSupportNames = nextSups
                    }, req);
                }
            }

            // 1c. Law 2 Exhaustive Joint Multi-Support Re-Link (when >= 2 supports are unlocked!):
            //     Runs C(16, k) regime combinatorics holding locked supports fixed so multi-gem pivots
            //     (e.g., Crit + Trinity, or Cold Conversion + Hypothermia + Pen) are discovered cleanly!
            if (unlockedSupportChips.Count >= 2)
            {
                var unlockedIdxSet = new HashSet<int>(unlockedSupportChips.Select(c => c.SupportIndex));
                var lockedSups = new List<string>();
                var lockedVec = new ModFeatureVec();
                for (int i = 0; i < curSups.Count; i++)
                {
                    if (!unlockedIdxSet.Contains(i))
                    {
                        lockedSups.Add(curSups[i]);
                        if (domain.SupportFeatures.TryGetValue(curSups[i], out var lv))
                            lockedVec.AddInPlace(in lv);
                    }
                }
                var lockedSupSet = new HashSet<string>(lockedSups, StringComparer.OrdinalIgnoreCase);

                // Filter profile compatible supports to exclude already-locked supports before C(m, k) scan
                var subProfile = profile.CloneWithCompatibleSupports(
                    profile.CompatibleSupports.Where(s => !lockedSupSet.Contains(s)).ToList());

                var jointRegimes = MatrixBuildScreener.FindBestRegimeSupportLinks(
                    subProfile, domain, supportLookup, baseReq.Baseline,
                    maxSupports: unlockedSupportChips.Count,
                    maxGemBudgetChaos: maxBudget,
                    allowAwakened: !options.ExcludeAwakenedGems,
                    fixedGearVec: lockedVec);

                foreach (var (regime, chosenUnlocked, _, _) in jointRegimes.Take(2))
                {
                    if (chosenUnlocked.Count != unlockedSupportChips.Count) continue;
                    var mergedSups = new List<string>(curSups);
                    int uPos = 0;
                    var swappedPairs = new List<string>();
                    double jointCost = 0.0;
                    foreach (var uc in unlockedSupportChips.OrderBy(c => c.SupportIndex))
                    {
                        string newSup = chosenUnlocked[uPos++];
                        mergedSups[uc.SupportIndex] = newSup;
                        if (!curSupSet.Contains(newSup))
                        {
                            swappedPairs.Add($"{curSups[uc.SupportIndex]}→{newSup}");
                            jointCost += supportLookup.TryGetValue(newSup, out var si) ? Math.Max(1.0, si.ChaosPrice) : 2.0;
                        }
                    }

                    // Only emit as Joint Re-Link when >= 2 gems actually change (1-gem swaps already covered above!)
                    if (swappedPairs.Count < 2 || jointCost > maxBudget) continue;

                    var req = CreateBaseRequest(character, options.PoBConfig);
                    req.SupportGemNames = mergedSups;
                    QueueCandidate(new BuildPerturbation
                    {
                        Id = $"jointsup:{regime}:{string.Join(",", mergedSups.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))}",
                        Kind = PerturbationKind.SupportSwap,
                        ColorKind = ArchetypeChipKind.Skill,
                        CategoryBadge = $"Joint Re-Link ({swappedPairs.Count}g)",
                        ConflictGroup = "Supports:Joint",
                        Title = $"Re-link {swappedPairs.Count} supports ({regime}): {string.Join(", ", swappedPairs.Take(2))}" + (swappedPairs.Count > 2 ? "…" : ""),
                        Detail = $"Exhaustive Law-2 multi-support optimization keeping locked supports intact:\n{string.Join(" | ", swappedPairs)}",
                        ChaosCost = jointCost,
                        DivineCost = jointCost / Math.Max(1.0, divRate),
                        NewSupportNames = mergedSups
                    }, req);
                }
            }
        }

        // ------------------------------------------------------------------
        // 2. UNLOCKED GEAR SLOT UNIQUE SWAPS + COUPLED 2-SLOT PAIRS
        // ------------------------------------------------------------------
        if (unlockedGearSlots.Count > 0)
        {
            progress?.Report($"Screening unique upgrades across {unlockedGearSlots.Count} unlocked gear slot(s)...");
            var curEqNames = character.EquippedItems.ToDictionary(e => e.Slot, e => e.Name, StringComparer.OrdinalIgnoreCase);
            int minList = options.HideScarceItems ? Math.Max(3, options.MinListingCount) : 0;

            // Live PoB Local Sensitivity Jacobian + Categorical Bridge Extraction (zero hardcoded item names!)
            // Surfaces hidden PerStat / PercentStat / Multiplier unique synergies that fixed-struct screeners miss.
            SensitivityJacobian? liveJacobian = null;
            HashSet<string>? activeBridges = null;
            if (AlgebraicCategory is not null)
            {
                try
                {
                    liveJacobian = await _pob.CalcSensitivityAsync(useCurrentBuild: true, ct: ct);
                    activeBridges = AlgebraicSolverAdapter.ExtractActiveBridgeObjects(
                        AlgebraicCategory,
                        liveJacobian,
                        character.EquippedItems.Where(e => e.Rarity.Equals("UNIQUE", StringComparison.OrdinalIgnoreCase)).Select(e => e.Name));
                }
                catch { /* Non-fatal: matrix screener still runs cleanly */ }
            }

            var topPerSlot = new Dictionary<string, List<UniqueItemInfo>>(StringComparer.OrdinalIgnoreCase);

            foreach (var slotName in unlockedGearSlots)
            {
                var targetGearSlot = GearSlotExtensions.FromPoBSlotName(slotName);
                if (targetGearSlot is null) continue;
                var querySlot = targetGearSlot == GearSlot.Ring2 ? GearSlot.Ring1 : targetGearSlot.Value;

                string currentlyEquipped = curEqNames.GetValueOrDefault(slotName, "");

                var legalInSlot = catalog.Uniques
                    .Where(u => u.Slot == querySlot)
                    .Where(u => !AlgebraicSolverAdapter.IsStructurallyHazardousUnique(u, AlgebraicCategory))
                    .Where(u => !u.Name.Equals(currentlyEquipped, StringComparison.OrdinalIgnoreCase))
                    .Where(u => u.ChaosPrice <= maxBudget)
                    .Where(u => minList <= 0 || u.ListingCount >= minList || !u.HasLivePrice)
                    .Where(u => IsUniqueCompatibleWithCharacterSlot(u, slotName, skill, character))
                    .ToList();

                var candidatesInSlot = legalInSlot
                    .Select(u =>
                    {
                        var uv = domain.GetUniqueVecForSocketSlot(u.Name, slotName == character.MainSkillSlot ? slotName : null);
                        var (est, _) = MatrixBuildScreener.EvaluateVector(profile, in uv, baseReq.Baseline, 1, 0);
                        bool hasExtra = domain.UniqueExtraSupports.TryGetValue(u.Name, out var uEs) && uEs.Count > 0;
                        double postMult = _posterior?.GetUniqueAcquisitionMultiplier(u.Name, ucbBeta: 0.25, isComplexModItem: hasExtra) ?? 1.0;
                        double defBonus = (uv.TotalEleRes * 0.002 + uv.FlatLife * 0.001 + uv.IncLife * 0.05) * baseEval.CombinedDps;
                        return (Item: u, Score: est * postMult + defBonus);
                    })
                    .OrderByDescending(x => x.Score)
                    .Take(5)
                    .Select(x => x.Item)
                    .ToList();

                // Fuse top PoE-agnostic Algebraic Jacobian + 2-hop StatCouplingCategory candidates (up to 2 extra per slot!)
                if (AlgebraicCategory is not null && liveJacobian is not null)
                {
                    var pickedSet = new HashSet<string>(candidatesInSlot.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
                    var algebraicTop = legalInSlot
                        .Where(u => !pickedSet.Contains(u.Name))
                        .Select(u =>
                        {
                            var ent = AlgebraicCategory.Universe.FindEntity("UniqueItem", u.Name);
                            double s = ent is not null
                                ? AlgebraicSolverAdapter.ScoreCandidateByAlgebra(
                                    ent, AlgebraicCategory, liveJacobian, activeBridges,
                                    profile.SkillModFlags, profile.SkillKeywordFlags)
                                : 0.0;
                            return (Item: u, Score: s);
                        })
                        .Where(x => x.Score > 0.03)
                        .OrderByDescending(x => x.Score)
                        .Take(2)
                        .Select(x => x.Item);
                    candidatesInSlot.AddRange(algebraicTop);
                }

                topPerSlot[slotName] = candidatesInSlot;

                foreach (var u in candidatesInSlot)
                {
                    var req = CreateBaseRequest(character, options.PoBConfig);
                    req.EquippedUniqueRawBySlot[slotName] = u.RawText;
                    double price = u.SixLinkChaosPrice > u.ChaosPrice && slotName.Equals(character.MainSkillSlot, StringComparison.OrdinalIgnoreCase) && character.MainSupportNames.Count >= 4
                        ? u.SixLinkChaosPrice
                        : u.ChaosPrice;
                    if (price > maxBudget) continue;

                    QueueCandidate(new BuildPerturbation
                    {
                        Id = $"gear:{slotName}:{u.Name}",
                        Kind = PerturbationKind.UniqueSwap,
                        ColorKind = ArchetypeChipKind.Unique,
                        CategoryBadge = $"Unique • {slotName}",
                        ConflictGroup = $"Slot:{slotName}",
                        Title = $"Equip {u.Name} ({slotName})",
                        Detail = string.IsNullOrWhiteSpace(currentlyEquipped)
                            ? $"Equips {u.Name} in {slotName}."
                            : $"Replaces {currentlyEquipped} in {slotName} with {u.Name}.",
                        ChaosCost = price,
                        DivineCost = price / Math.Max(1.0, divRate),
                        OverrideUniqueRawBySlot = new() { [slotName] = u.RawText },
                        OverrideUniqueNameBySlot = new() { [slotName] = u.Name }
                    }, req);
                }
            }

            // Coupled 2-slot unique pairs across top unlocked slots (captures 2-item synergies!)
            var pairSlots = topPerSlot.Where(kv => kv.Value.Count > 0).Select(kv => kv.Key).Take(3).ToList();
            for (int a = 0; a < pairSlots.Count; a++)
            {
                for (int b = a + 1; b < pairSlots.Count; b++)
                {
                    string sA = pairSlots[a], sB = pairSlots[b];
                    var uA = topPerSlot[sA][0];
                    var uB = topPerSlot[sB][0];
                    if (uA.Name.Equals(uB.Name, StringComparison.OrdinalIgnoreCase) && !(sA.StartsWith("Ring") && sB.StartsWith("Ring")))
                        continue;
                    double pairPrice = uA.ChaosPrice + uB.ChaosPrice;
                    if (pairPrice > maxBudget) continue;

                    var req = CreateBaseRequest(character, options.PoBConfig);
                    req.EquippedUniqueRawBySlot[sA] = uA.RawText;
                    req.EquippedUniqueRawBySlot[sB] = uB.RawText;
                    QueueCandidate(new BuildPerturbation
                    {
                        Id = $"pair:{sA}={uA.Name}+{sB}={uB.Name}",
                        Kind = PerturbationKind.CoupledUniquePair,
                        ColorKind = ArchetypeChipKind.Unique,
                        CategoryBadge = "2-Slot Pair",
                        ConflictGroup = $"Pair:{sA}+{sB}",
                        Title = $"Pair {uA.Name} + {uB.Name}",
                        Detail = $"Coupled 2-slot swap: {sA} → {uA.Name} and {sB} → {uB.Name}.",
                        ChaosCost = pairPrice,
                        DivineCost = pairPrice / Math.Max(1.0, divRate),
                        OverrideUniqueRawBySlot = new() { [sA] = uA.RawText, [sB] = uB.RawText },
                        OverrideUniqueNameBySlot = new() { [sA] = uA.Name, [sB] = uB.Name }
                    }, req);
                }
            }
        }

        // ------------------------------------------------------------------
        // 3. 0-REGRET AMULET ANOINT SWAPS (Unlocked Anoint Chip)
        // ------------------------------------------------------------------
        if (anointUnlocked)
        {
            progress?.Report("Screening 0-Regret Amulet Anoint upgrades...");
            var topAnoints = treeSolver.RankTopAnointCandidates(profile, character.AllocatedNodeIds, character.AnointNotable, count: 6);
            foreach (var (notable, _) in topAnoints)
            {
                var req = CreateBaseRequest(character, options.PoBConfig);
                req.SolvedTree = new SolvedTreeSpec { AnointNotable = notable }; // Anoint-only override on imported Amulet!
                QueueCandidate(new BuildPerturbation
                {
                    Id = $"anoint:{notable}",
                    Kind = PerturbationKind.AnointSwap,
                    ColorKind = ArchetypeChipKind.Ascendancy,
                    CategoryBadge = "Amulet Anoint",
                    ConflictGroup = "Anoint",
                    Title = $"Anoint: {notable}",
                    Detail = string.IsNullOrWhiteSpace(character.AnointNotable)
                        ? $"Anoint {notable} onto your Amulet (0 Regrets)."
                        : $"Swap Amulet Anoint from {character.AnointNotable} → {notable} (0 Regrets).",
                    ChaosCost = 15.0,
                    DivineCost = 15.0 / Math.Max(1.0, divRate),
                    RegretCost = 0,
                    NewAnointNotable = notable
                }, req);
            }
        }

        // ------------------------------------------------------------------
        // 4. REGRET-BUDGETED MASTERY & PASSIVE TREE PERTURBATIONS
        // ------------------------------------------------------------------
        if (treeUnlocked && character.AllocatedNodeIds.Count >= 10)
        {
            progress?.Report($"Searching passive tree & mastery swaps (up to {options.RegretBudget} Regrets)...");

            // 4a. 1-Regret Mastery Swaps
            var masterySwaps = treeSolver.EnumerateMasterySwaps(character.MasterySelections, profile, maxCandidates: 4);
            foreach (var (mId, newEffId, oldDesc, newDesc, _) in masterySwaps)
            {
                var nextMasteries = new Dictionary<int, int>(character.MasterySelections) { [mId] = newEffId };
                var req = CreateBaseRequest(character, options.PoBConfig);
                req.SolvedTree = new SolvedTreeSpec
                {
                    ClassId = character.ClassId,
                    AscendClassId = character.AscendClassId,
                    NodeIds = character.AllocatedNodeIds.ToList(),
                    MasterySelections = nextMasteries,
                    TreeHash = $"m_{mId}_{newEffId}"
                };
                QueueCandidate(new BuildPerturbation
                {
                    Id = $"mastery:{mId}:{newEffId}",
                    Kind = PerturbationKind.MasterySwap,
                    ColorKind = ArchetypeChipKind.Keystone,
                    CategoryBadge = "Mastery (1 Regret)",
                    ConflictGroup = "Tree",
                    Title = $"Mastery → {Truncate(newDesc, 44)}",
                    Detail = $"1 Regret Mastery swap: {oldDesc} → {newDesc}",
                    ChaosCost = 1.0,
                    DivineCost = 1.0 / Math.Max(1.0, divRate),
                    RegretCost = 1,
                    NewTreeNodeIds = character.AllocatedNodeIds.ToList(),
                    NewMasterySelections = nextMasteries
                }, req);
            }

            // 4b. Regret-Budgeted Branch Respecs (DPS & eHP passes!)
            var dpsRespecs = treeSolver.PerturbTreeWithinRegretBudget(
                profile, character.ClassId, character.AscendClassId,
                character.AllocatedNodeIds, character.MasterySelections,
                lockedKeystones, options.RegretBudget, preferEhp: false);
            var ehpRespecs = treeSolver.PerturbTreeWithinRegretBudget(
                profile, character.ClassId, character.AscendClassId,
                character.AllocatedNodeIds, character.MasterySelections,
                lockedKeystones, options.RegretBudget, preferEhp: true);

            foreach (var cand in dpsRespecs.Concat(ehpRespecs).Take(5))
            {
                var req = CreateBaseRequest(character, options.PoBConfig);
                req.SolvedTree = new SolvedTreeSpec
                {
                    ClassId = character.ClassId,
                    AscendClassId = character.AscendClassId,
                    NodeIds = cand.NewNodeIds,
                    MasterySelections = cand.NewMasteries,
                    TreeHash = $"respec_{cand.RegretCost}_{cand.Title.GetHashCode():X}"
                };
                QueueCandidate(new BuildPerturbation
                {
                    Id = $"tree:{cand.RegretCost}:{string.Join(",", cand.AllocatedNames)}",
                    Kind = PerturbationKind.TreeRespec,
                    ColorKind = ArchetypeChipKind.Keystone,
                    CategoryBadge = $"Tree ({cand.RegretCost} Regrets)",
                    ConflictGroup = "Tree",
                    Title = cand.Title,
                    Detail = cand.Detail,
                    ChaosCost = cand.RegretCost * 0.6,
                    DivineCost = (cand.RegretCost * 0.6) / Math.Max(1.0, divRate),
                    RegretCost = cand.RegretCost,
                    NewTreeNodeIds = cand.NewNodeIds,
                    NewMasterySelections = cand.NewMasteries
                }, req);
            }
        }

        // ------------------------------------------------------------------
        // 5. FULL LAW-3 ORTHOGONAL UTILITY: MARK, ARCANIST BRAND + HEX, CWDT GUARD & FREE-MANA AURAS
        // ------------------------------------------------------------------
        if (utilityUnlocked)
        {
            progress?.Report("Checking Mark on Hit, Arcanist Brand + Hex, CWDT Guard & Aura additions...");
            var existingAuras = new HashSet<string>(character.ActiveAuras, StringComparer.OrdinalIgnoreCase);

            bool hasMark = existingAuras.Any(a => a.Contains("Mark", StringComparison.OrdinalIgnoreCase));
            bool hasHex = existingAuras.Any(a =>
                a.Contains("Conductivity", StringComparison.OrdinalIgnoreCase)
                || a.Contains("Frostbite", StringComparison.OrdinalIgnoreCase)
                || a.Contains("Flammability", StringComparison.OrdinalIgnoreCase)
                || a.Contains("Elemental Weakness", StringComparison.OrdinalIgnoreCase)
                || a.Contains("Despair", StringComparison.OrdinalIgnoreCase)
                || a.Contains("Vulnerability", StringComparison.OrdinalIgnoreCase)
                || a.Contains("Punishment", StringComparison.OrdinalIgnoreCase)
                || a.Contains("Temporal Chains", StringComparison.OrdinalIgnoreCase));

            if (!hasMark && !skill.IsDoT)
            {
                string markName = skill.IsProjectile ? "Sniper's Mark" : "Assassin's Mark";
                var sec = new List<SecondarySkillGroupRequest>
                {
                    new() { SkillGemName = markName, SupportGemNames = ["Mark On Hit"], Slot = "Helmet", IncludeInFullDPS = false }
                };
                var req = CreateBaseRequest(character, options.PoBConfig);
                req.SecondaryGroups = sec;
                QueueCandidate(new BuildPerturbation
                {
                    Id = $"util:mark:{markName}",
                    Kind = PerturbationKind.UtilityAdd,
                    ColorKind = ArchetypeChipKind.DeliveryLoop,
                    CategoryBadge = "Utility (Mark)",
                    ConflictGroup = "Utility:CurseOrMark",
                    Title = $"Add Mark on Hit + {markName}",
                    Detail = $"Zero-click boss Mark setup (2 sockets, automatic single-target multiplier).",
                    ChaosCost = 4.0,
                    DivineCost = 4.0 / Math.Max(1.0, divRate),
                    AddedSecondaryGroups = sec
                }, req);
            }

            if (!hasHex)
            {
                string bestHex = PickBestHexForSkill(skill, profile);
                var sec = new List<SecondarySkillGroupRequest>
                {
                    new() { SkillGemName = bestHex, SupportGemNames = ["Arcanist Brand"], Slot = "Helmet", IncludeInFullDPS = false }
                };
                var req = CreateBaseRequest(character, options.PoBConfig);
                req.SecondaryGroups = sec;
                QueueCandidate(new BuildPerturbation
                {
                    Id = $"util:hex:{bestHex}",
                    Kind = PerturbationKind.UtilityAdd,
                    ColorKind = ArchetypeChipKind.DeliveryLoop,
                    CategoryBadge = "Utility (Hex)",
                    ConflictGroup = "Utility:CurseOrMark",
                    Title = $"Add Arcanist Brand + {bestHex}",
                    Detail = $"Automated boss Curse setup ({bestHex}) via Arcanist Brand (2 sockets).",
                    ChaosCost = 4.0,
                    DivineCost = 4.0 / Math.Max(1.0, divRate),
                    AddedSecondaryGroups = sec
                }, req);
            }

            bool hasGuard = existingAuras.Any(a =>
                a.Contains("Molten Shell", StringComparison.OrdinalIgnoreCase)
                || a.Contains("Immortal Call", StringComparison.OrdinalIgnoreCase)
                || a.Contains("Steelskin", StringComparison.OrdinalIgnoreCase));
            if (!hasGuard)
            {
                foreach (var guard in new[] { "Molten Shell", "Immortal Call" })
                {
                    var sec = new List<SecondarySkillGroupRequest>
                    {
                        new() { SkillGemName = guard, SupportGemNames = ["Cast when Damage Taken"], Slot = "Gloves", IncludeInFullDPS = false }
                    };
                    var req = CreateBaseRequest(character, options.PoBConfig);
                    req.SecondaryGroups = sec;
                    QueueCandidate(new BuildPerturbation
                    {
                        Id = $"util:guard:{guard}",
                        Kind = PerturbationKind.UtilityAdd,
                        ColorKind = ArchetypeChipKind.DefenseShell,
                        CategoryBadge = "Utility (Guard)",
                        ConflictGroup = "Utility:Guard",
                        Title = $"Add CWDT + {guard}",
                        Detail = $"Automated Cast when Damage Taken defensive Guard setup (2 sockets).",
                        ChaosCost = 4.0,
                        DivineCost = 4.0 / Math.Max(1.0, divRate),
                        AddedSecondaryGroups = sec
                    }, req);
                }
            }

            // Free-Mana Aura / Herald additions (only when character has genuine unreserved mana headroom!)
            if (baseEval.ManaUnreserved >= 120)
            {
                string[] candidateAuras = skill.IsSpell
                    ? ["Zealotry", "Hatred", "Wrath", "Malevolence", "Herald of Ice", "Herald of Ash", "Herald of Thunder", "Tempest Shield", "Discipline", "Determination", "Grace"]
                    : ["Hatred", "Wrath", "Anger", "Pride", "Malevolence", "Herald of Ice", "Herald of Ash", "Herald of Purity", "Precision", "Tempest Shield", "Determination", "Grace"];

                foreach (var aura in candidateAuras)
                {
                    if (existingAuras.Contains(aura)) continue;
                    var sec = new List<SecondarySkillGroupRequest>
                    {
                        new() { SkillGemName = aura, SupportGemNames = [], Slot = "Boots", IncludeInFullDPS = false }
                    };
                    var req = CreateBaseRequest(character, options.PoBConfig);
                    req.SecondaryGroups = sec;
                    QueueCandidate(new BuildPerturbation
                    {
                        Id = $"util:aura:{aura}",
                        Kind = PerturbationKind.UtilityAdd,
                        ColorKind = ArchetypeChipKind.ScalingAxis,
                        CategoryBadge = "Aura / Herald",
                        ConflictGroup = "Utility:Aura",
                        Title = $"Add {aura} (free mana)",
                        Detail = $"Uses your unreserved mana headroom ({baseEval.ManaUnreserved:0} free) — verified by PoB for positive remaining mana.",
                        ChaosCost = 2.0,
                        DivineCost = 2.0 / Math.Max(1.0, divRate),
                        AddedSecondaryGroups = sec
                    }, req);
                }
            }
        }

        // ------------------------------------------------------------------
        // 6. DYNAMIC MICRO-BATCH WORK-STEALING PoB VERIFICATION ACROSS WORKERS!
        //    Uses small micro-batches (2-3 candidates) so fast workers dynamically steal
        //    remaining work with zero straggler tail stalls and continuous progress updates.
        // ------------------------------------------------------------------
        progress?.Report($"[26%] Testing upgrades (0/{pending.Count})...");
        var verified = new List<BuildPerturbation>();
        var rebalancePool = new List<BuildPerturbation>();
        var activeSkillRound1Scores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        int filteredByProtectCount = 0;

        if (pending.Count > 0)
        {
            int microBatchSize = pending.Count > 60 ? 3 : 2;
            var chunks = pending
                .Select((item, idx) => (item, idx))
                .GroupBy(x => x.idx / microBatchSize)
                .Select(g => g.Select(x => x.item).ToList())
                .ToList();

            var chunkResultsBag = new System.Collections.Concurrent.ConcurrentBag<(List<(BuildPerturbation Template, PoBEvalRequest Req)> Chunk, List<PoBEvalResult> Results)>();
            int completedItems = 0;
            int totalItems = pending.Count;
            long lastProgTick = 0;

            var parallelOpts = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Max(1, _pob.WorkerCount),
                CancellationToken = ct
            };

            await Parallel.ForEachAsync(chunks, parallelOpts, async (chunk, token) =>
            {
                var res = await _pob.BatchEvaluateAsync(chunk.Select(c => c.Req).ToList(), token);
                chunkResultsBag.Add((chunk, res));

                int done = Interlocked.Add(ref completedItems, chunk.Count);
                if (progress is not null)
                {
                    long now = Environment.TickCount64;
                    long prev = Interlocked.Read(ref lastProgTick);
                    if (done >= totalItems || (now - prev >= 80 && Interlocked.CompareExchange(ref lastProgTick, now, prev) == prev))
                    {
                        int pct = 26 + (int)Math.Round(46.0 * Math.Min(done, totalItems) / Math.Max(1, totalItems));
                        progress.Report($"[{pct}%] Testing upgrades ({Math.Min(done, totalItems)}/{totalItems})...");
                    }
                }
            });

            var allChunkResults = chunkResultsBag.ToArray();

            double baseMinRes = Math.Min(baseEval.FireResist, Math.Min(baseEval.ColdResist, baseEval.LightningResist));
            var baseSupVec = new ModFeatureVec();
            foreach (var sn in character.MainSupportNames)
                if (domain.SupportFeatures.TryGetValue(sn, out var sv))
                    baseSupVec.AddInPlace(in sv);
            var (baseMatDpsForCalib, _) = MatrixBuildScreener.EvaluateVector(profile, in baseSupVec, baseReq.Baseline, 0, 0);

            foreach (var (chunk, results) in allChunkResults)
            {
                for (int i = 0; i < Math.Min(chunk.Count, results.Count); i++)
                {
                    var cand = chunk[i].Template;
                    var ev = results[i];
                    if (!ev.Success) continue;

                    // E-step writeback: record exact unconfounded single-unique PoB-vs-Matrix ratio into shared posterior
                    // (runs BEFORE positive-only filter so bait/negative surprises are learned too!)
                    if (_posterior is not null && cand.Kind == PerturbationKind.UniqueSwap
                        && cand.OverrideUniqueNameBySlot is { Count: 1 } && baseEval.CombinedDps > 1.0 && baseMatDpsForCalib > 1.0)
                    {
                        var (uSl, uNm) = cand.OverrideUniqueNameBySlot.First();
                        var withVec = baseSupVec;
                        var uv = domain.GetUniqueVecForSocketSlot(uNm, uSl == character.MainSkillSlot ? uSl : null);
                        withVec.AddInPlace(in uv);
                        var (withMatDps, _) = MatrixBuildScreener.EvaluateVector(profile, in withVec, baseReq.Baseline, 1, 0);
                        if (withMatDps > 1.0)
                        {
                            double matRatio = withMatDps / baseMatDpsForCalib;
                            double pobRatio = ev.CombinedDps / baseEval.CombinedDps;
                            _posterior.ObserveSingleUniqueMarginal(uNm, matRatio, pobRatio);
                        }
                    }

                    if (ev.CombinedDps <= 0) continue;

                    double deltaDpsPct = (ev.CombinedDps / Math.Max(1.0, baseEval.CombinedDps) - 1.0) * 100.0;
                    double deltaEhpPct = baseEval.EffectiveHealthPool > 100
                        ? (ev.EffectiveHealthPool / baseEval.EffectiveHealthPool - 1.0) * 100.0
                        : 0.0;

                    if (cand.Kind == PerturbationKind.ActiveSkillSwap && !string.IsNullOrWhiteSpace(cand.NewActiveSkillName))
                        activeSkillRound1Scores[cand.NewActiveSkillName] = deltaDpsPct;

                    // Keep only genuine positive upgrades!
                    if (deltaDpsPct < 0.8 && deltaEhpPct < 3.5) continue;

                    // Smart mana feasibility check (handles Eldritch Battery, Lifetap/Blood Magic, and tight-mana baselines)
                    if (!IsManaFeasible(ev, baseEval, hasEldritchBattery))
                        continue;

                    double newMinRes = Math.Min(ev.FireResist, Math.Min(ev.ColdResist, ev.LightningResist));
                    var notes = new List<string>();
                    if (newMinRes < Math.Min(74.5, baseMinRes - 1.5))
                        notes.Add($"Res {newMinRes:0}%");
                    if (deltaEhpPct < -6.0)
                        notes.Add($"eHP {deltaEhpPct:+0.0;-0.0}%");

                    double compositeGain = deltaDpsPct + deltaEhpPct * 0.35;
                    double costDenom = Math.Max(10.0, cand.ChaosCost + cand.RegretCost * 3.0);
                    double roi = compositeGain / Math.Log10(costDenom + 10.0);
                    double newSurv = BuildFeelEvaluator.ComputeSurvivability(ev).SurvivabilityScore;
                    bool needsRebalance = notes.Count > 0;

                    var pert = new BuildPerturbation
                    {
                        Id = cand.Id,
                        Kind = cand.Kind,
                        ColorKind = cand.ColorKind,
                        CategoryBadge = cand.CategoryBadge,
                        ConflictGroup = cand.ConflictGroup,
                        Title = cand.Title,
                        Detail = cand.Detail,
                        DeltaDpsPct = Math.Round(deltaDpsPct, 1),
                        DeltaEhpPct = Math.Round(deltaEhpPct, 1),
                        NewDps = ev.CombinedDps,
                        NewEhp = ev.EffectiveHealthPool,
                        NewSurvivabilityScore = Math.Round(newSurv, 2),
                        ChaosCost = cand.ChaosCost,
                        DivineCost = cand.DivineCost,
                        RegretCost = cand.RegretCost,
                        RoiScore = Math.Round(roi, 2),
                        NeedsRebalance = needsRebalance,
                        FeasibilityNote = !needsRebalance
                            ? "Safe (Res & Mana OK)"
                            : "Rebalance: " + string.Join(" · ", notes),
                        NewActiveSkillName = cand.NewActiveSkillName,
                        OverrideUniqueRawBySlot = cand.OverrideUniqueRawBySlot,
                        OverrideUniqueNameBySlot = cand.OverrideUniqueNameBySlot,
                        NewSupportNames = cand.NewSupportNames,
                        NewAnointNotable = cand.NewAnointNotable,
                        NewTreeNodeIds = cand.NewTreeNodeIds,
                        NewMasterySelections = cand.NewMasterySelections,
                        AddedSecondaryGroups = cand.AddedSecondaryGroups,
                        PreviewEval = ev
                    };

                    if (options.ProtectResistsAndEhp && needsRebalance)
                    {
                        filteredByProtectCount++;
                        // Keep non-catastrophic strong upgrades in the fallback rebalance pool
                        // so unlocking rare resist gear never results in a silent empty table!
                        if (newMinRes >= 20.0 && deltaEhpPct >= -35.0 && deltaDpsPct >= 2.0)
                            rebalancePool.Add(pert);
                        continue;
                    }

                    verified.Add(pert);
                }
            }

            // Anti-empty-table safeguard: when ProtectResistsAndEhp filtered out gear swaps
            // (because swapping any rare resist piece dips ele res until another slot is rebalanced),
            // surface the top rebalanceable upgrades clearly badged so the user sees actionable options!
            if (options.ProtectResistsAndEhp && verified.Count < 8 && rebalancePool.Count > 0)
            {
                int need = Math.Min(12 - verified.Count, rebalancePool.Count);
                foreach (var rb in rebalancePool
                    .OrderByDescending(x => x.RoiScore)
                    .ThenByDescending(x => x.DeltaDpsPct)
                    .Take(need))
                {
                    verified.Add(rb);
                }
            }
        }

        // ------------------------------------------------------------------
        // 6b. COUPLED ACTIVE SKILL + SUPPORT RE-LINK (When BOTH Main Skill & Supports are unlocked!)
        //     Re-optimizes unlocked support slots for the top candidate active skills so skills that
        //     need different supports (e.g. Rain of Arrows without Returning Proj, or a Transfigured gem
        //     with a different scaling tag) are evaluated fairly in live PoB!
        // ------------------------------------------------------------------
        int skillRelinkEvaluated = 0;
        if (activeSkillUnlocked && unlockedSupportChips.Count >= 1 && activeSkillCandidates.Count > 0 && character.MainSupportNames.Count > 0)
        {
            string curStem = GetBaseSkillStem(skill.Name);
            var topSkillsToRelink = activeSkillCandidates
                .OrderByDescending(s => GetBaseSkillStem(s.Name).Equals(curStem, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenByDescending(s => activeSkillRound1Scores.TryGetValue(s.Name, out double sc) ? sc : -999.0)
                .Take(5)
                .ToList();

            var relinkBatch = new List<(BuildPerturbation Template, PoBEvalRequest Req, ActiveSkillInfo Skill)>();
            var curSups = character.MainSupportNames;
            var unlockedIdxSet = new HashSet<int>(unlockedSupportChips.Select(c => c.SupportIndex));
            var lockedSupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < curSups.Count; i++)
                if (!unlockedIdxSet.Contains(i))
                    lockedSupNames.Add(curSups[i]);

            foreach (var candSkill in topSkillsToRelink)
            {
                if (ct.IsCancellationRequested) break;
                double skillPrice = EstimateActiveSkillChaosPrice(candSkill);
                if (skillPrice > maxBudget) continue;

                var candProfile = await _pob.GetSkillBaseProfileAsync(
                    candSkill.Name, profWep, character.UseTwoHandBaseline, baseReq.Baseline,
                    [], options.ExcludeAwakenedGems, true, ct);
                if (candProfile is null) continue;

                var candContext = EvalContextState.FromSkillAndTopology(
                    candProfile, profWep, character.UseTwoHandBaseline, charOffhand,
                    gearTier: 2, isCi: charIsCi, statsOverride: charStatProfile, extraConditions: charConditions);
                var candDomain = features.BuildSkillDomain(candProfile, charStatProfile, charConditions, gearTier: 2, context: candContext);

                var lockedVec = new ModFeatureVec();
                foreach (var ls in lockedSupNames)
                    if (candDomain.SupportFeatures.TryGetValue(ls, out var lv))
                        lockedVec.AddInPlace(in lv);

                var subProf = candProfile.CloneWithCompatibleSupports(
                    candProfile.CompatibleSupports.Where(s => !lockedSupNames.Contains(s)).ToList());
                var regimes = MatrixBuildScreener.FindBestRegimeSupportLinks(
                    subProf, candDomain, supportLookup, baseReq.Baseline,
                    maxSupports: unlockedSupportChips.Count,
                    maxGemBudgetChaos: Math.Max(10.0, maxBudget - skillPrice),
                    allowAwakened: !options.ExcludeAwakenedGems,
                    fixedGearVec: lockedVec);

                if (regimes.Count == 0 || regimes[0].Supports.Count != unlockedSupportChips.Count)
                    continue;

                var mergedSups = new List<string>(curSups);
                var curSupSet = new HashSet<string>(curSups, StringComparer.OrdinalIgnoreCase);
                int uPos = 0;
                double gemCost = 0.0;
                var changedSups = new List<string>();
                foreach (var uc in unlockedSupportChips.OrderBy(c => c.SupportIndex))
                {
                    string ns = regimes[0].Supports[uPos++];
                    mergedSups[uc.SupportIndex] = ns;
                    if (!curSupSet.Contains(ns))
                    {
                        changedSups.Add($"{curSups[uc.SupportIndex]}→{ns}");
                        gemCost += supportLookup.TryGetValue(ns, out var si) ? Math.Max(1.0, si.ChaosPrice) : 2.0;
                    }
                }

                double totCost = skillPrice + gemCost;
                if (changedSups.Count == 0 || totCost > maxBudget) continue;

                var req = CreateBaseRequest(character, options.PoBConfig);
                req.SkillGemName = candSkill.Name;
                req.SupportGemNames = mergedSups;
                req.MainActiveSkillIndex = 1;
                req.MainSkillStageCount = 0;
                req.MainSkillCount = 1;

                relinkBatch.Add((new BuildPerturbation
                {
                    Id = $"skillrelink:{candSkill.Name}",
                    Kind = PerturbationKind.ActiveSkillSwap,
                    ColorKind = ArchetypeChipKind.Skill,
                    CategoryBadge = "Skill + Re-Link",
                    ConflictGroup = "ActiveSkill",
                    Title = $"{candSkill.Name} + {changedSups.Count}g Re-Link",
                    Detail = $"Swap main skill to {candSkill.Name} and re-link {changedSups.Count} unlocked support{(changedSups.Count == 1 ? "" : "s")}: {string.Join(" | ", changedSups)}",
                    ChaosCost = totCost,
                    DivineCost = totCost / Math.Max(1.0, divRate),
                    NewActiveSkillName = candSkill.Name,
                    NewSupportNames = mergedSups
                }, req, candSkill));
            }

            if (relinkBatch.Count > 0)
            {
                progress?.Report($"[76%] Testing {relinkBatch.Count} active skill & support re-links...");
                var relinkRes = await _pob.BatchEvaluateAsync(relinkBatch.Select(x => x.Req).ToList(), ct);
                skillRelinkEvaluated = relinkBatch.Count;
                double baseMinRes = Math.Min(baseEval.FireResist, Math.Min(baseEval.ColdResist, baseEval.LightningResist));

                for (int i = 0; i < Math.Min(relinkBatch.Count, relinkRes.Count); i++)
                {
                    var cand = relinkBatch[i].Template;
                    var ev = relinkRes[i];
                    if (!ev.Success || ev.CombinedDps <= 0) continue;
                    if (!IsManaFeasible(ev, baseEval, hasEldritchBattery)) continue;

                    double deltaDpsPct = (ev.CombinedDps / Math.Max(1.0, baseEval.CombinedDps) - 1.0) * 100.0;
                    double deltaEhpPct = baseEval.EffectiveHealthPool > 100
                        ? (ev.EffectiveHealthPool / baseEval.EffectiveHealthPool - 1.0) * 100.0
                        : 0.0;
                    if (deltaDpsPct < 0.8 && deltaEhpPct < 3.5) continue;

                    // Only add if it genuinely improves over the drop-in active skill swap (or drop-in wasn't positive)
                    if (activeSkillRound1Scores.TryGetValue(relinkBatch[i].Skill.Name, out double dropInPct)
                        && dropInPct >= 0.8 && deltaDpsPct <= dropInPct + 1.0)
                        continue;

                    double newMinRes = Math.Min(ev.FireResist, Math.Min(ev.ColdResist, ev.LightningResist));
                    var notes = new List<string>();
                    if (newMinRes < Math.Min(74.5, baseMinRes - 1.5)) notes.Add($"Res {newMinRes:0}%");
                    if (deltaEhpPct < -6.0) notes.Add($"eHP {deltaEhpPct:+0.0;-0.0}%");
                    if (options.ProtectResistsAndEhp && notes.Count > 0) continue;

                    double compositeGain = deltaDpsPct + deltaEhpPct * 0.35;
                    double costDenom = Math.Max(10.0, cand.ChaosCost);
                    double roi = compositeGain / Math.Log10(costDenom + 10.0);

                    verified.Add(new BuildPerturbation
                    {
                        Id = cand.Id,
                        Kind = cand.Kind,
                        ColorKind = cand.ColorKind,
                        CategoryBadge = cand.CategoryBadge,
                        ConflictGroup = cand.ConflictGroup,
                        Title = cand.Title,
                        Detail = cand.Detail,
                        DeltaDpsPct = Math.Round(deltaDpsPct, 1),
                        DeltaEhpPct = Math.Round(deltaEhpPct, 1),
                        NewDps = ev.CombinedDps,
                        NewEhp = ev.EffectiveHealthPool,
                        NewSurvivabilityScore = Math.Round(BuildFeelEvaluator.ComputeSurvivability(ev).SurvivabilityScore, 2),
                        ChaosCost = cand.ChaosCost,
                        DivineCost = cand.DivineCost,
                        RegretCost = 0,
                        RoiScore = Math.Round(roi, 2),
                        NeedsRebalance = notes.Count > 0,
                        FeasibilityNote = notes.Count == 0 ? "Safe (Res & Mana OK)" : "Rebalance: " + string.Join(" · ", notes),
                        NewActiveSkillName = cand.NewActiveSkillName,
                        NewSupportNames = cand.NewSupportNames,
                        PreviewEval = ev
                    });
                }
            }
        }

        // ------------------------------------------------------------------
        // 7. UNCAPPED MONOTONE-CONVERGED ITERATIVE EM — JOINT UPGRADE PACKAGES!
        //    Iteratively extends the cross-block upgrade bundle (Gear + Re-Linked Supports +
        //    Anoint + Tree/Mastery + Utility) while exact live PoB utility strictly climbs
        //    (>= +1.5% DPS or >= +10% EHP) within Chaos, Regret, Mana & Resist feasibility.
        //    Terminates automatically at the exact fixed point with no arbitrary T_max cap!
        // ------------------------------------------------------------------
        int emEvaluated = 0;
        if (verified.Count >= 2)
        {
            progress?.Report("[82%] Testing multi-slot upgrade bundles...");
            double baseMinRes = Math.Min(baseEval.FireResist, Math.Min(baseEval.ColdResist, baseEval.LightningResist));
            var emBundles = new List<(BuildPerturbation Template, PoBEvalRequest Req)>();
            bool allowRebalanceInEm = !options.ProtectResistsAndEhp || verified.All(v => v.NeedsRebalance);

            // 7a. Uncapped Monotone-Converged Iterative EM Cross-Block Bundle:
            //     Starts from the top single Round-1 move and iteratively verifies adding the best
            //     remaining non-conflicting block in live PoB until no feasible addition improves PoB!
            var rankedRound1 = verified
                .Where(v => v.DeltaDpsPct >= 1.5 || v.DeltaEhpPct >= 10.0)
                .OrderByDescending(x => x.RoiScore)
                .ThenByDescending(x => x.DeltaDpsPct)
                .ToList();

            if (rankedRound1.Count >= 2)
            {
                var curParts = new List<BuildPerturbation> { rankedRound1[0] };
                var usedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var usedGearSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var triedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { rankedRound1[0].Id };
                bool usedAnySupport = rankedRound1[0].ConflictGroup.StartsWith("Support", StringComparison.OrdinalIgnoreCase)
                    || rankedRound1[0].NewSupportNames is { Count: > 0 };
                if (!string.IsNullOrWhiteSpace(rankedRound1[0].ConflictGroup)) usedGroups.Add(rankedRound1[0].ConflictGroup);
                if (rankedRound1[0].OverrideUniqueNameBySlot is { } initSlots)
                    foreach (var sl in initSlots.Keys) usedGearSlots.Add(sl);

                double curChaos = rankedRound1[0].ChaosCost;
                int curRegrets = rankedRound1[0].RegretCost;
                double curDps = rankedRound1[0].NewDps;
                double curEhp = rankedRound1[0].NewEhp;
                PoBEvalResult? bestBundleEval = null;

                while (!ct.IsCancellationRequested)
                {
                    var nextExtensions = new List<BuildPerturbation>();
                    foreach (var v in rankedRound1)
                    {
                        if (nextExtensions.Count >= 2) break;
                        if (triedIds.Contains(v.Id)) continue;
                        if (curChaos + v.ChaosCost > maxBudget) continue;
                        if (curRegrets + v.RegretCost > options.RegretBudget) continue;
                        if (!string.IsNullOrWhiteSpace(v.ConflictGroup) && usedGroups.Contains(v.ConflictGroup)) continue;
                        bool isSup = v.ConflictGroup.StartsWith("Support", StringComparison.OrdinalIgnoreCase)
                            || v.NewSupportNames is { Count: > 0 };
                        if (isSup && usedAnySupport) continue;
                        if (v.OverrideUniqueNameBySlot is { Count: > 0 } && v.OverrideUniqueNameBySlot.Keys.Any(k => usedGearSlots.Contains(k)))
                            continue;
                        nextExtensions.Add(v);
                    }

                    if (nextExtensions.Count == 0) break; // Fixed point: no non-conflicting feasible extensions left!

                    var extBatch = new List<(BuildPerturbation Ext, List<BuildPerturbation> Parts, PoBEvalRequest Req)>();
                    foreach (var ext in nextExtensions)
                    {
                        triedIds.Add(ext.Id);
                        var testParts = new List<BuildPerturbation>(curParts) { ext };
                        var (_, testReq) = BuildMergedPackageCandidate(
                            $"em:step:{testParts.Count}:{ext.Id}", "", "", character, testParts,
                            options.PoBConfig, curChaos + ext.ChaosCost, curRegrets + ext.RegretCost, divRate);
                        extBatch.Add((ext, testParts, testReq));
                    }

                    var extResults = await _pob.BatchEvaluateAsync(extBatch.Select(x => x.Req).ToList(), ct);
                    emEvaluated += extBatch.Count;

                    BuildPerturbation? acceptedExt = null;
                    PoBEvalResult? acceptedEval = null;
                    double bestComposite = 0.0;

                    for (int ei = 0; ei < Math.Min(extBatch.Count, extResults.Count); ei++)
                    {
                        var ev = extResults[ei];
                        if (!ev.Success || ev.CombinedDps <= 0) continue;
                        if (!IsManaFeasible(ev, baseEval, hasEldritchBattery)) continue;

                        double newMinRes = Math.Min(ev.FireResist, Math.Min(ev.ColdResist, ev.LightningResist));
                        double dEhpFromBase = baseEval.EffectiveHealthPool > 100
                            ? (ev.EffectiveHealthPool / baseEval.EffectiveHealthPool - 1.0) * 100.0
                            : 0.0;
                        if (!allowRebalanceInEm
                            && (newMinRes < Math.Min(74.5, baseMinRes - 1.5) || dEhpFromBase < -6.0))
                            continue;
                        if (newMinRes < 20.0 || dEhpFromBase < -35.0)
                            continue;

                        double stepDpsGainPct = curDps > 1.0 ? (ev.CombinedDps / curDps - 1.0) * 100.0 : 0.0;
                        double stepEhpGainPct = curEhp > 100.0 ? (ev.EffectiveHealthPool / curEhp - 1.0) * 100.0 : 0.0;

                        // Strict monotone convergence condition: must add >= +1.5% real PoB DPS OR >= +10% EHP without losing DPS!
                        bool strictlyImproves = stepDpsGainPct >= 1.5 || (stepEhpGainPct >= 10.0 && stepDpsGainPct >= -1.0);
                        if (!strictlyImproves) continue;

                        double score = stepDpsGainPct + stepEhpGainPct * 0.35;
                        if (score > bestComposite)
                        {
                            bestComposite = score;
                            acceptedExt = extBatch[ei].Ext;
                            acceptedEval = ev;
                        }
                    }

                    if (acceptedExt is null || acceptedEval is null)
                        break; // Monotone fixed point reached!

                    curParts.Add(acceptedExt);
                    if (!string.IsNullOrWhiteSpace(acceptedExt.ConflictGroup)) usedGroups.Add(acceptedExt.ConflictGroup);
                    if (acceptedExt.ConflictGroup.StartsWith("Support", StringComparison.OrdinalIgnoreCase)
                        || acceptedExt.NewSupportNames is { Count: > 0 }) usedAnySupport = true;
                    if (acceptedExt.OverrideUniqueNameBySlot is not null)
                        foreach (var sl in acceptedExt.OverrideUniqueNameBySlot.Keys) usedGearSlots.Add(sl);
                    curChaos += acceptedExt.ChaosCost;
                    curRegrets += acceptedExt.RegretCost;
                    curDps = acceptedEval.CombinedDps;
                    curEhp = acceptedEval.EffectiveHealthPool;
                    bestBundleEval = acceptedEval;
                }

                if (curParts.Count >= 2 && bestBundleEval is not null)
                {
                    var (pkgTemplate, _) = BuildMergedPackageCandidate(
                        "em:bundle:converged",
                        $"Upgrade Bundle ({curParts.Count} swaps): " + string.Join(" + ", curParts.Take(2).Select(p => ShortTitle(p.Title))) + (curParts.Count > 2 ? $" +{curParts.Count - 2} more" : ""),
                        "Multi-slot upgrade bundle:\n· " + string.Join("\n· ", curParts.Select(p => $"{p.CategoryBadge}: {p.Title} ({p.DeltaDpsDisplay} DPS)")),
                        character, curParts, options.PoBConfig, curChaos, curRegrets, divRate);

                    double deltaDpsPct = (bestBundleEval.CombinedDps / Math.Max(1.0, baseEval.CombinedDps) - 1.0) * 100.0;
                    double deltaEhpPct = baseEval.EffectiveHealthPool > 100
                        ? (bestBundleEval.EffectiveHealthPool / baseEval.EffectiveHealthPool - 1.0) * 100.0
                        : 0.0;
                    double newMinRes = Math.Min(bestBundleEval.FireResist, Math.Min(bestBundleEval.ColdResist, bestBundleEval.LightningResist));
                    var notes = new List<string>();
                    if (newMinRes < Math.Min(74.5, baseMinRes - 1.5)) notes.Add($"Res {newMinRes:0}%");
                    if (deltaEhpPct < -6.0) notes.Add($"eHP {deltaEhpPct:+0.0;-0.0}%");
                    double compositeGain = deltaDpsPct + deltaEhpPct * 0.35;
                    double costDenom = Math.Max(10.0, pkgTemplate.ChaosCost + pkgTemplate.RegretCost * 3.0);
                    double roi = compositeGain / Math.Log10(costDenom + 10.0);

                    verified.Add(new BuildPerturbation
                    {
                        Id = pkgTemplate.Id,
                        Kind = pkgTemplate.Kind,
                        ColorKind = pkgTemplate.ColorKind,
                        CategoryBadge = pkgTemplate.CategoryBadge,
                        ConflictGroup = pkgTemplate.ConflictGroup,
                        Title = pkgTemplate.Title,
                        Detail = pkgTemplate.Detail,
                        DeltaDpsPct = Math.Round(deltaDpsPct, 1),
                        DeltaEhpPct = Math.Round(deltaEhpPct, 1),
                        NewDps = bestBundleEval.CombinedDps,
                        NewEhp = bestBundleEval.EffectiveHealthPool,
                        NewSurvivabilityScore = Math.Round(BuildFeelEvaluator.ComputeSurvivability(bestBundleEval).SurvivabilityScore, 2),
                        ChaosCost = pkgTemplate.ChaosCost,
                        DivineCost = pkgTemplate.DivineCost,
                        RegretCost = pkgTemplate.RegretCost,
                        RoiScore = Math.Round(roi, 2),
                        NeedsRebalance = notes.Count > 0,
                        FeasibilityNote = notes.Count == 0 ? "Safe (Res & Mana OK)" : "Rebalance: " + string.Join(" · ", notes),
                        NewActiveSkillName = pkgTemplate.NewActiveSkillName,
                        OverrideUniqueRawBySlot = pkgTemplate.OverrideUniqueRawBySlot,
                        OverrideUniqueNameBySlot = pkgTemplate.OverrideUniqueNameBySlot,
                        NewSupportNames = pkgTemplate.NewSupportNames,
                        NewAnointNotable = pkgTemplate.NewAnointNotable,
                        NewTreeNodeIds = pkgTemplate.NewTreeNodeIds,
                        NewMasterySelections = pkgTemplate.NewMasterySelections,
                        AddedSecondaryGroups = pkgTemplate.AddedSecondaryGroups,
                        PreviewEval = bestBundleEval
                    });
                }
            }

            // 7b. Coupled Gear <-> Support EM Pivot (when >= 1 gear slot AND >= 2 supports are unlocked!):
            //     Conditions Law-2 Support Re-Link directly on the top unlocked unique candidate so
            //     conversion / crit / flat-damage gear swaps re-optimize the entire link set jointly!
            if (unlockedGearSlots.Count > 0 && unlockedSupportChips.Count >= 2 && character.MainSupportNames.Count > 0)
            {
                var topUniquePert = verified
                    .Where(v => v.Kind == PerturbationKind.UniqueSwap && v.OverrideUniqueNameBySlot is { Count: 1 })
                    .OrderByDescending(v => v.DeltaDpsPct)
                    .FirstOrDefault();

                if (topUniquePert is not null)
                {
                    var (uSlot, uName) = topUniquePert.OverrideUniqueNameBySlot!.First();
                    var curSups = character.MainSupportNames;
                    var unlockedIdxSet = new HashSet<int>(unlockedSupportChips.Select(c => c.SupportIndex));
                    var lockedSupSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var gearPlusLockedVec = domain.GetUniqueVecForSocketSlot(uName, uSlot == character.MainSkillSlot ? uSlot : null);
                    for (int i = 0; i < curSups.Count; i++)
                    {
                        if (!unlockedIdxSet.Contains(i))
                        {
                            lockedSupSet.Add(curSups[i]);
                            if (domain.SupportFeatures.TryGetValue(curSups[i], out var lv))
                                gearPlusLockedVec.AddInPlace(in lv);
                        }
                    }

                    var subProfile = profile.CloneWithCompatibleSupports(
                        profile.CompatibleSupports.Where(s => !lockedSupSet.Contains(s)).ToList());
                    var pivotRegimes = MatrixBuildScreener.FindBestRegimeSupportLinks(
                        subProfile, domain, supportLookup, baseReq.Baseline,
                        maxSupports: unlockedSupportChips.Count,
                        maxGemBudgetChaos: Math.Max(10.0, maxBudget - topUniquePert.ChaosCost),
                        allowAwakened: !options.ExcludeAwakenedGems,
                        fixedGearVec: gearPlusLockedVec);

                    if (pivotRegimes.Count > 0 && pivotRegimes[0].Supports.Count == unlockedSupportChips.Count)
                    {
                        var curSupSet = new HashSet<string>(curSups, StringComparer.OrdinalIgnoreCase);
                        var mergedSups = new List<string>(curSups);
                        int uPos = 0;
                        double gemCost = 0.0;
                        var changed = new List<string>();
                        foreach (var uc in unlockedSupportChips.OrderBy(c => c.SupportIndex))
                        {
                            string ns = pivotRegimes[0].Supports[uPos++];
                            mergedSups[uc.SupportIndex] = ns;
                            if (!curSupSet.Contains(ns))
                            {
                                changed.Add($"{curSups[uc.SupportIndex]}→{ns}");
                                gemCost += supportLookup.TryGetValue(ns, out var si) ? Math.Max(1.0, si.ChaosPrice) : 2.0;
                            }
                        }

                        double pivotCost = topUniquePert.ChaosCost + gemCost;
                        if (changed.Count >= 1 && pivotCost <= maxBudget)
                        {
                            var supPart = new BuildPerturbation
                            {
                                Id = $"em:pivotsup:{uName}",
                                Kind = PerturbationKind.SupportSwap,
                                CategoryBadge = "Joint Re-Link",
                                Title = $"Re-link ({string.Join(", ", changed.Take(2))})",
                                ChaosCost = gemCost,
                                NewSupportNames = mergedSups
                            };
                            var (pivTemplate, pivReq) = BuildMergedPackageCandidate(
                                $"em:pivot:{uSlot}:{uName}",
                                $"Gear + Links: {uName} + {changed.Count}g Re-Link",
                                $"Gear swap paired with updated {character.MainSkillSlot} supports for {uName} ({uSlot}):\n· Gear: {topUniquePert.Title}\n· Supports: {string.Join(" · ", changed)}",
                                character, [topUniquePert, supPart], options.PoBConfig, pivotCost, 0, divRate);
                            emBundles.Add((pivTemplate, pivReq));
                        }
                    }
                }
            }

            if (emBundles.Count > 0)
            {
                progress?.Report($"[92%] Checking {emBundles.Count} gear & link bundle{(emBundles.Count == 1 ? "" : "s")}...");
                var emRes = await _pob.BatchEvaluateAsync(emBundles.Select(b => b.Req).ToList(), ct);
                emEvaluated += emBundles.Count;
                double bestSingleDps = verified.Max(v => v.DeltaDpsPct);

                for (int i = 0; i < Math.Min(emBundles.Count, emRes.Count); i++)
                {
                    var cand = emBundles[i].Template;
                    var ev = emRes[i];
                    if (!ev.Success || ev.CombinedDps <= 0) continue;
                    if (!IsManaFeasible(ev, baseEval, hasEldritchBattery)) continue;

                    double deltaDpsPct = (ev.CombinedDps / Math.Max(1.0, baseEval.CombinedDps) - 1.0) * 100.0;
                    double deltaEhpPct = baseEval.EffectiveHealthPool > 100
                        ? (ev.EffectiveHealthPool / baseEval.EffectiveHealthPool - 1.0) * 100.0
                        : 0.0;

                    // Only emit a joint package if it genuinely outperforms the best single tweak!
                    if (deltaDpsPct <= bestSingleDps + 2.0 && deltaEhpPct < 15.0) continue;

                    double newMinRes = Math.Min(ev.FireResist, Math.Min(ev.ColdResist, ev.LightningResist));
                    var notes = new List<string>();
                    if (newMinRes < Math.Min(74.5, baseMinRes - 1.5)) notes.Add($"Res {newMinRes:0}%");
                    if (deltaEhpPct < -6.0) notes.Add($"eHP {deltaEhpPct:+0.0;-0.0}%");
                    if (!allowRebalanceInEm && notes.Count > 0) continue;
                    if (newMinRes < 20.0 || deltaEhpPct < -35.0) continue;

                    double compositeGain = deltaDpsPct + deltaEhpPct * 0.35;
                    double costDenom = Math.Max(10.0, cand.ChaosCost + cand.RegretCost * 3.0);
                    double roi = compositeGain / Math.Log10(costDenom + 10.0);

                    verified.Add(new BuildPerturbation
                    {
                        Id = cand.Id,
                        Kind = cand.Kind,
                        ColorKind = cand.ColorKind,
                        CategoryBadge = cand.CategoryBadge,
                        ConflictGroup = cand.ConflictGroup,
                        Title = cand.Title,
                        Detail = cand.Detail,
                        DeltaDpsPct = Math.Round(deltaDpsPct, 1),
                        DeltaEhpPct = Math.Round(deltaEhpPct, 1),
                        NewDps = ev.CombinedDps,
                        NewEhp = ev.EffectiveHealthPool,
                        NewSurvivabilityScore = Math.Round(BuildFeelEvaluator.ComputeSurvivability(ev).SurvivabilityScore, 2),
                        ChaosCost = cand.ChaosCost,
                        DivineCost = cand.DivineCost,
                        RegretCost = cand.RegretCost,
                        RoiScore = Math.Round(roi, 2),
                        NeedsRebalance = notes.Count > 0,
                        FeasibilityNote = notes.Count == 0 ? "Safe (Res & Mana OK)" : "Rebalance: " + string.Join(" · ", notes),
                        NewActiveSkillName = cand.NewActiveSkillName,
                        OverrideUniqueRawBySlot = cand.OverrideUniqueRawBySlot,
                        OverrideUniqueNameBySlot = cand.OverrideUniqueNameBySlot,
                        NewSupportNames = cand.NewSupportNames,
                        NewAnointNotable = cand.NewAnointNotable,
                        NewTreeNodeIds = cand.NewTreeNodeIds,
                        NewMasterySelections = cand.NewMasterySelections,
                        AddedSecondaryGroups = cand.AddedSecondaryGroups,
                        PreviewEval = ev
                    });
                }
            }
        }

        sw.Stop();
        var ranked = verified
            .OrderBy(v => v.NeedsRebalance ? 1 : 0)
            .ThenByDescending(v => v.RoiScore)
            .ThenByDescending(v => v.DeltaDpsPct)
            .Take(40)
            .ToList();

        MarkUpgradeParetoFrontier(ranked, baseEval.CombinedDps);
        PopulateInlineBarWidths(ranked);

        return new BuildOptimizationRunResult
        {
            BaselineEval = baseEval,
            Suggestions = ranked,
            EvaluatedCandidates = pending.Count + skillRelinkEvaluated + emEvaluated + 1,
            FilteredByProtectCount = filteredByProtectCount,
            ElapsedSeconds = sw.Elapsed.TotalSeconds
        };
    }

    /// <summary>
    /// Cumulatively applies all user-checked perturbations onto the imported character and runs ONE
    /// exact PoB LuaJIT evaluation (optionally generating a full shareable PoB export code!).
    /// </summary>
    public async Task<PoBEvalResult> EvaluateAppliedStackAsync(
        ImportedCharacterInfo character,
        IReadOnlyList<BuildPerturbation> appliedPerturbations,
        PoBConfigState pobConfig,
        bool includeExportCode = false,
        CancellationToken ct = default)
    {
        var req = CreateBaseRequest(character, pobConfig);
        req.IncludeExportCode = includeExportCode;

        var mergedSupports = character.MainSupportNames.ToList();
        var mergedSecGroups = new List<SecondarySkillGroupRequest>();
        string? mergedAnoint = null;
        List<int>? mergedNodeIds = null;
        Dictionary<int, int>? mergedMasteries = null;

        foreach (var p in appliedPerturbations)
        {
            if (!string.IsNullOrWhiteSpace(p.NewActiveSkillName))
            {
                req.SkillGemName = p.NewActiveSkillName;
                req.MainActiveSkillIndex = 1;
                req.MainSkillStageCount = 0;
                req.MainSkillCount = 1;
            }
            if (p.OverrideUniqueRawBySlot is not null)
            {
                foreach (var (slot, raw) in p.OverrideUniqueRawBySlot)
                    req.EquippedUniqueRawBySlot[slot] = raw;
            }
            if (p.NewSupportNames is { Count: > 0 })
            {
                // Merge per-index support diffs cleanly when stacking multiple 1-gem swaps!
                if (p.NewSupportNames.Count == mergedSupports.Count)
                {
                    for (int i = 0; i < mergedSupports.Count; i++)
                    {
                        if (i < character.MainSupportNames.Count
                            && !p.NewSupportNames[i].Equals(character.MainSupportNames[i], StringComparison.OrdinalIgnoreCase))
                        {
                            mergedSupports[i] = p.NewSupportNames[i];
                        }
                    }
                }
                else
                {
                    mergedSupports = p.NewSupportNames.ToList();
                }
            }
            if (!string.IsNullOrWhiteSpace(p.NewAnointNotable))
                mergedAnoint = p.NewAnointNotable;
            if (p.NewTreeNodeIds is { Count: > 0 })
                mergedNodeIds = p.NewTreeNodeIds.ToList();
            if (p.NewMasterySelections is not null)
                mergedMasteries = new Dictionary<int, int>(p.NewMasterySelections);
            if (p.AddedSecondaryGroups is { Count: > 0 })
                mergedSecGroups.AddRange(p.AddedSecondaryGroups);
        }

        req.SupportGemNames = mergedSupports;
        req.SecondaryGroups = mergedSecGroups;

        if (mergedNodeIds is not null || !string.IsNullOrWhiteSpace(mergedAnoint))
        {
            req.SolvedTree = new SolvedTreeSpec
            {
                ClassId = character.ClassId,
                AscendClassId = character.AscendClassId,
                NodeIds = mergedNodeIds ?? new List<int>(),
                MasterySelections = mergedMasteries ?? new Dictionary<int, int>(character.MasterySelections),
                AnointNotable = mergedAnoint ?? "",
                TreeHash = $"stack_{mergedNodeIds?.Count ?? 0}_{mergedAnoint}"
            };
        }

        return await _pob.EvaluateAsync(req, ct);
    }

    private static (BuildPerturbation Template, PoBEvalRequest Req) BuildMergedPackageCandidate(
        string id,
        string title,
        string detail,
        ImportedCharacterInfo character,
        IReadOnlyList<BuildPerturbation> parts,
        PoBConfigState pobConfig,
        double totalChaos,
        int totalRegrets,
        double divRate)
    {
        var req = CreateBaseRequest(character, pobConfig);
        var mergedRawBySlot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var mergedNameBySlot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? mergedActiveSkill = null;
        var mergedSupports = character.MainSupportNames.ToList();
        bool anySupportChanged = false;
        var mergedSecGroups = new List<SecondarySkillGroupRequest>();
        string? mergedAnoint = null;
        List<int>? mergedNodeIds = null;
        Dictionary<int, int>? mergedMasteries = null;

        foreach (var p in parts)
        {
            if (!string.IsNullOrWhiteSpace(p.NewActiveSkillName))
            {
                mergedActiveSkill = p.NewActiveSkillName;
                req.SkillGemName = p.NewActiveSkillName;
                req.MainActiveSkillIndex = 1;
                req.MainSkillStageCount = 0;
                req.MainSkillCount = 1;
            }
            if (p.OverrideUniqueRawBySlot is not null)
            {
                foreach (var (slot, raw) in p.OverrideUniqueRawBySlot)
                {
                    mergedRawBySlot[slot] = raw;
                    req.EquippedUniqueRawBySlot[slot] = raw;
                }
            }
            if (p.OverrideUniqueNameBySlot is not null)
            {
                foreach (var (slot, name) in p.OverrideUniqueNameBySlot)
                    mergedNameBySlot[slot] = name;
            }
            if (p.NewSupportNames is { Count: > 0 })
            {
                anySupportChanged = true;
                if (p.NewSupportNames.Count == mergedSupports.Count)
                {
                    for (int i = 0; i < mergedSupports.Count; i++)
                    {
                        if (i < character.MainSupportNames.Count
                            && !p.NewSupportNames[i].Equals(character.MainSupportNames[i], StringComparison.OrdinalIgnoreCase))
                        {
                            mergedSupports[i] = p.NewSupportNames[i];
                        }
                    }
                }
                else
                {
                    mergedSupports = p.NewSupportNames.ToList();
                }
            }
            if (!string.IsNullOrWhiteSpace(p.NewAnointNotable))
                mergedAnoint = p.NewAnointNotable;
            if (p.NewTreeNodeIds is { Count: > 0 })
                mergedNodeIds = p.NewTreeNodeIds.ToList();
            if (p.NewMasterySelections is not null)
                mergedMasteries = new Dictionary<int, int>(p.NewMasterySelections);
            if (p.AddedSecondaryGroups is { Count: > 0 })
                mergedSecGroups.AddRange(p.AddedSecondaryGroups);
        }

        req.SupportGemNames = mergedSupports;
        req.SecondaryGroups = mergedSecGroups;

        if (mergedNodeIds is not null || !string.IsNullOrWhiteSpace(mergedAnoint))
        {
            req.SolvedTree = new SolvedTreeSpec
            {
                ClassId = character.ClassId,
                AscendClassId = character.AscendClassId,
                NodeIds = mergedNodeIds ?? new List<int>(),
                MasterySelections = mergedMasteries ?? new Dictionary<int, int>(character.MasterySelections),
                AnointNotable = mergedAnoint ?? "",
                TreeHash = $"pkg_{id}_{mergedNodeIds?.Count ?? 0}_{mergedAnoint}"
            };
        }

        var template = new BuildPerturbation
        {
            Id = id,
            Kind = PerturbationKind.JointPackage,
            ColorKind = ArchetypeChipKind.ScalingAxis,
            CategoryBadge = "Upgrade Bundle",
            ConflictGroup = "Package:Joint",
            Title = title,
            Detail = detail,
            ChaosCost = totalChaos,
            DivineCost = totalChaos / Math.Max(1.0, divRate),
            RegretCost = totalRegrets,
            NewActiveSkillName = mergedActiveSkill,
            OverrideUniqueRawBySlot = mergedRawBySlot.Count > 0 ? mergedRawBySlot : null,
            OverrideUniqueNameBySlot = mergedNameBySlot.Count > 0 ? mergedNameBySlot : null,
            NewSupportNames = anySupportChanged ? mergedSupports : null,
            NewAnointNotable = mergedAnoint,
            NewTreeNodeIds = mergedNodeIds,
            NewMasterySelections = mergedMasteries,
            AddedSecondaryGroups = mergedSecGroups.Count > 0 ? mergedSecGroups : null
        };

        return (template, req);
    }

    private static string ShortTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return title;
        int colonIdx = title.IndexOf(':');
        if (colonIdx > 0 && colonIdx < 28)
            return title[..colonIdx].Trim();
        return title.Length <= 26 ? title : title[..25] + "…";
    }

    public static void MarkUpgradeParetoFrontier(IList<BuildPerturbation> upgrades, double baselineDps)
    {
        foreach (var u in upgrades)
            u.IsParetoOptimal = false;
        if (upgrades.Count == 0) return;

        // 2D Pareto frontier minimizing effective chaos cost and maximizing NewDps!
        var ordered = upgrades
            .Where(u => u.NewDps > baselineDps * 1.005)
            .OrderBy(u => u.ChaosCost + u.RegretCost * 0.5)
            .ThenByDescending(u => u.NewDps)
            .ToList();

        double bestDpsSoFar = baselineDps;
        foreach (var u in ordered)
        {
            if (u.NewDps > bestDpsSoFar * 1.005)
            {
                u.IsParetoOptimal = true;
                bestDpsSoFar = u.NewDps;
            }
        }

        // Also highlight the strongest pure defensive upgrade if none was already marked
        var bestDef = upgrades
            .Where(u => !u.IsParetoOptimal && u.DeltaEhpPct >= 10.0)
            .OrderByDescending(u => u.DeltaEhpPct)
            .FirstOrDefault();
        if (bestDef is not null)
            bestDef.IsParetoOptimal = true;
    }

    private static bool IsManaFeasible(PoBEvalResult ev, PoBEvalResult baseEval, bool hasEldritchBattery)
    {
        if (ev.ManaUnreserved < 0 && ev.ManaUnreserved < baseEval.ManaUnreserved - 5.0)
            return false;
        if (hasEldritchBattery || baseEval.EsCost > 0.5 || ev.EsCost > 0.5)
        {
            if (ev.ManaCost > 1.0 && (ev.EnergyShield + Math.Max(0.0, ev.ManaUnreserved)) < ev.ManaCost)
                return false;
            return true;
        }
        bool baseCouldPay = baseEval.ManaCost <= 1.0 || baseEval.ManaUnreserved >= baseEval.ManaCost;
        if (baseCouldPay && ev.ManaCost > 1.0 && ev.ManaUnreserved < ev.ManaCost)
            return false;
        if (!baseCouldPay && ev.ManaUnreserved < baseEval.ManaUnreserved - 5.0)
            return false;
        return true;
    }

    private static PoBEvalRequest CreateBaseRequest(ImportedCharacterInfo character, PoBConfigState pobConfig) => new()
    {
        SkillGemName = character.MainSkillName,
        SupportGemNames = character.MainSupportNames.ToList(),
        MainSkillSlot = string.IsNullOrWhiteSpace(character.MainSkillSlot) ? "Body Armour" : character.MainSkillSlot,
        MainSkillCount = Math.Max(1, character.MainSkillCount),
        MainSkillStageCount = Math.Max(0, character.MainSkillStageCount),
        MainActiveSkillIndex = Math.Max(1, character.MainActiveSkillIndex),
        UseFullDps = character.MainSkillCount > 1,
        WeaponBaseCategory = string.IsNullOrWhiteSpace(character.WeaponBaseCategory) ? "None" : character.WeaponBaseCategory,
        UseTwoHandBaseline = character.UseTwoHandBaseline,
        Baseline = new BaselineConfig
        {
            CharacterLevel = character.Level > 0 ? character.Level : 90,
            ImportedBuildHash = character.BuildHash,
            IsBossConfig = !pobConfig.EnemyIsBoss.Equals("None", StringComparison.OrdinalIgnoreCase),
            PoBConfig = pobConfig.Clone()
        }
    };

    private static bool IsUniqueCompatibleWithCharacterSlot(
        UniqueItemInfo u,
        string slotName,
        ActiveSkillInfo skill,
        ImportedCharacterInfo character)
    {
        if (slotName == "Weapon 2")
        {
            if (character.WeaponBaseCategory.Contains("Bow", StringComparison.OrdinalIgnoreCase))
                return u.ItemClass.Contains("Quiver", StringComparison.OrdinalIgnoreCase);
            if (u.ItemClass.Contains("Shield", StringComparison.OrdinalIgnoreCase))
                return true;
            // Allow 1H offhand weapons for Dual Wield / 1H Spell builds (never 2H or Bow/Quiver)
            if (!character.UseTwoHandBaseline && !u.IsTwoHanded
                && !u.ItemClass.Contains("Quiver", StringComparison.OrdinalIgnoreCase)
                && !u.ItemClass.Contains("Bow", StringComparison.OrdinalIgnoreCase))
            {
                if (skill.IsSpell && !skill.IsAttack)
                    return u.ItemClass is "Wand" or "Sceptre" or "Dagger" or "Rune Dagger";
                if (skill.AllowedWeaponTypes.Count == 0) return true;
                return skill.AllowedWeaponTypes.Any(w =>
                    u.ItemClass.Equals(w, StringComparison.OrdinalIgnoreCase));
            }
            return false;
        }
        if (slotName == "Weapon 1")
        {
            if (skill.IsSpell && !skill.IsAttack)
                return u.ItemClass is "Wand" or "Staff" or "Warstaff" or "Sceptre" or "Dagger" or "Rune Dagger";
            if (skill.AllowedWeaponTypes.Count == 0) return true;
            return skill.AllowedWeaponTypes.Any(w =>
                u.ItemClass.Equals(w, StringComparison.OrdinalIgnoreCase)
                || (w.Equals("Staff", StringComparison.OrdinalIgnoreCase) && u.ItemClass.Contains("Staff", StringComparison.OrdinalIgnoreCase)));
        }
        return true;
    }

    private static (BilinearStatProfile StatProfile, ConditionTokens Conditions) BuildCharacterBilinearState(
        ImportedCharacterInfo character,
        PoBEvalResult baseEval,
        SkillBaseProfile profile,
        PoBConfigState cfg)
    {
        bool isCi = (baseEval.Life <= 1.5 && baseEval.EnergyShield >= 1500.0)
            || character.AllocatedKeystones.Contains("Chaos Inoculation", StringComparer.OrdinalIgnoreCase);
        bool isDualWield = !character.UseTwoHandBaseline
            && character.EquippedItems.Any(i => i.Slot.Equals("Weapon 2", StringComparison.OrdinalIgnoreCase)
                && !i.BaseType.Contains("Shield", StringComparison.OrdinalIgnoreCase)
                && !i.BaseType.Contains("Quiver", StringComparison.OrdinalIgnoreCase));
        bool hasCurseOrMark = character.ActiveAuras.Any(a =>
            a.Contains("Mark", StringComparison.OrdinalIgnoreCase)
            || a.Contains("Weakness", StringComparison.OrdinalIgnoreCase)
            || a.Contains("Conductivity", StringComparison.OrdinalIgnoreCase)
            || a.Contains("Frostbite", StringComparison.OrdinalIgnoreCase)
            || a.Contains("Flammability", StringComparison.OrdinalIgnoreCase)
            || a.Contains("Despair", StringComparison.OrdinalIgnoreCase)
            || a.Contains("Vulnerability", StringComparison.OrdinalIgnoreCase));

        var conds = BilinearStatProfile.BuildDefaultConditions(profile, isCi, isDualWield, hasCurseOrMark);
        if (cfg.UsePowerCharges) conds |= ConditionTokens.HasPowerChg;
        if (cfg.UseFrenzyCharges) conds |= ConditionTokens.HasFrenzyChg;
        if (cfg.UseEnduranceCharges) conds |= ConditionTokens.HasEndurChg;
        if (cfg.ConditionLowLife) conds |= ConditionTokens.IsLowLife;
        if (cfg.ConditionLeeching || cfg.ConditionFullLife) conds |= ConditionTokens.IsLeeching;
        if (cfg.ConditionEnemyChilled || cfg.ConditionEnemyFrozen) conds |= ConditionTokens.HasCold;
        if (cfg.ConditionEnemyShocked) conds |= ConditionTokens.HasLightning;
        if (cfg.ConditionEnemyIgnited) conds |= ConditionTokens.HasFire;

        int ailments = ((conds & ConditionTokens.HasCold) != 0 ? 1 : 0)
            + ((conds & ConditionTokens.HasLightning) != 0 ? 1 : 0)
            + ((conds & ConditionTokens.HasFire) != 0 ? 1 : 0)
            + (cfg.ConditionEnemyPoisoned ? 1 : 0)
            + (cfg.ConditionEnemyBleeding ? 1 : 0);

        float str = (float)Math.Max(100.0, baseEval.Str);
        float dex = (float)Math.Max(100.0, baseEval.Dex);
        float intel = (float)Math.Max(100.0, baseEval.Int);
        bool hasOmni = character.EquippedItems.Any(i => i.Name.Contains("Omniscience", StringComparison.OrdinalIgnoreCase));

        var stat = new BilinearStatProfile(
            Str: str,
            Dex: dex,
            Int: intel,
            Omni: hasOmni ? (str + dex + intel) : 0f,
            EnergyShield: (float)Math.Max(0.0, baseEval.EnergyShield),
            Armour: isCi ? 6000f : 18000f,
            Evasion: 18000f,
            Mana: (float)Math.Max(400.0, baseEval.ManaUnreserved * 4.0),
            Life: (float)Math.Max(1.0, baseEval.Life),
            Accuracy: profile.IsAttack ? 3500f : 0f,
            PowerCharges: cfg.UsePowerCharges ? 6f : (profile.IsDoT ? 0f : 3f),
            FrenzyCharges: cfg.UseFrenzyCharges ? 6f : (profile.IsAttack ? 3f : 0f),
            EnduranceCharges: cfg.UseEnduranceCharges ? 4f : 3f,
            AilmentsOnEnemy: Math.Max(1f, ailments),
            Rage: profile.IsAttack && profile.IsMelee ? 25f : 0f,
            Level: Math.Max(70f, character.Level > 0 ? character.Level : 90f),
            Resonance: (conds & ConditionTokens.IsMultiEle) != 0 ? 50f : 0f,
            ElusiveEffect: (conds & ConditionTokens.HasElusive) != 0 ? 150f : 0f);

        return (stat, conds);
    }

    private static string PickBestHexForSkill(ActiveSkillInfo skill, SkillBaseProfile profile)
    {
        if (profile.BaseChaosHit > Math.Max(profile.BasePhysHit, profile.BaseColdHit + profile.BaseFireHit + profile.BaseLightHit) * 0.5f
            || skill.Tags.Contains("Chaos", StringComparer.OrdinalIgnoreCase))
            return "Despair";
        float eleSum = profile.BaseFireHit + profile.BaseColdHit + profile.BaseLightHit;
        if (eleSum > profile.BasePhysHit * 0.5f)
        {
            int activeEles = (profile.BaseFireHit > eleSum * 0.2f ? 1 : 0)
                + (profile.BaseColdHit > eleSum * 0.2f ? 1 : 0)
                + (profile.BaseLightHit > eleSum * 0.2f ? 1 : 0);
            if (activeEles >= 2) return "Elemental Weakness";
            if (profile.BaseLightHit >= profile.BaseColdHit && profile.BaseLightHit >= profile.BaseFireHit) return "Conductivity";
            if (profile.BaseColdHit >= profile.BaseFireHit) return "Frostbite";
            return "Flammability";
        }
        return "Vulnerability";
    }

    private static string Truncate(string s, int maxLen) =>
        s.Length <= maxLen ? s : s[..(maxLen - 1)] + "…";

    /// <summary>
    /// Computes proportional inline micro-bar widths (px) for Δ DPS and Δ EHP table cells
    /// so players can visually scan upgrade magnitude at a glance.
    /// </summary>
    public static void PopulateInlineBarWidths(IReadOnlyList<BuildPerturbation> items)
    {
        if (items.Count == 0) return;
        double maxDps = Math.Max(10.0, items.Max(x => Math.Abs(x.DeltaDpsPct)));
        double maxEhp = Math.Max(10.0, items.Max(x => Math.Abs(x.DeltaEhpPct)));
        foreach (var item in items)
        {
            double dpsFrac = Math.Clamp(Math.Abs(item.DeltaDpsPct) / maxDps, 0.0, 1.0);
            double ehpFrac = Math.Clamp(Math.Abs(item.DeltaEhpPct) / maxEhp, 0.0, 1.0);
            item.DpsBarWidth = Math.Abs(item.DeltaDpsPct) < 0.1 ? 0.0 : Math.Round(6.0 + dpsFrac * 52.0, 1);
            item.EhpBarWidth = Math.Abs(item.DeltaEhpPct) < 0.5 ? 0.0 : Math.Round(5.0 + ehpFrac * 44.0, 1);
        }
    }

    /// <summary>
    /// Builds a clean, grouped Before -> After character diff from an imported character and one or more
    /// active perturbations (either a single hovered/selected preview or a cumulatively applied stack).
    /// </summary>
    public List<CharacterDiffItem> BuildCharacterDiffItems(
        ImportedCharacterInfo character,
        IReadOnlyList<BuildPerturbation> activeChanges,
        double divineRate = 150.0)
        => BuildCharacterDiffItems(character, activeChanges, ResolveTreeNode, ResolveMasteryEffect, divineRate);

    public static List<CharacterDiffItem> BuildCharacterDiffItems(
        ImportedCharacterInfo character,
        IReadOnlyList<BuildPerturbation> activeChanges,
        Func<int, (string Name, bool IsNotableOrKeystone)>? nodeResolver = null,
        Func<int, (string MasteryName, string Description)>? masteryResolver = null,
        double divineRate = 150.0)
    {
        var diffs = new List<CharacterDiffItem>();
        if (activeChanges.Count == 0) return diffs;

        static string FormatCost(double chaos, int regrets, double divRate)
        {
            var parts = new List<string>();
            if (chaos > 0.5)
                parts.Add(chaos >= divRate ? $"{chaos / Math.Max(1.0, divRate):0.#}d" : $"{chaos:0}c");
            if (regrets > 0)
                parts.Add($"{regrets} Regret{(regrets == 1 ? "" : "s")}");
            return parts.Count == 0 ? "Free" : string.Join(" · ", parts);
        }

        // Merge final state cumulatively in exact application order (mirrors EvaluateAppliedStackAsync!)
        var mergedGear = new Dictionary<string, (string UniqueName, BuildPerturbation Source)>(StringComparer.OrdinalIgnoreCase);
        string? mergedActiveSkill = null;
        BuildPerturbation? activeSkillSource = null;
        List<string>? mergedSupports = null;
        BuildPerturbation? supportSource = null;
        string? mergedAnoint = null;
        BuildPerturbation? anointSource = null;
        List<int>? mergedTreeNodes = null;
        BuildPerturbation? treeSource = null;
        Dictionary<int, int>? mergedMasteries = null;
        BuildPerturbation? masterySource = null;
        var mergedUtilities = new List<(SecondarySkillGroupRequest Group, BuildPerturbation Source)>();

        foreach (var p in activeChanges)
        {
            if (!string.IsNullOrWhiteSpace(p.NewActiveSkillName))
            {
                mergedActiveSkill = p.NewActiveSkillName;
                activeSkillSource = p;
            }
            if (p.OverrideUniqueNameBySlot is { Count: > 0 })
            {
                foreach (var (slot, uName) in p.OverrideUniqueNameBySlot)
                    mergedGear[slot] = (uName, p);
            }
            if (p.NewSupportNames is { Count: > 0 })
            {
                mergedSupports = p.NewSupportNames;
                supportSource = p;
            }
            if (!string.IsNullOrWhiteSpace(p.NewAnointNotable))
            {
                mergedAnoint = p.NewAnointNotable;
                anointSource = p;
            }
            if (p.NewTreeNodeIds is { Count: > 0 })
            {
                mergedTreeNodes = p.NewTreeNodeIds;
                treeSource = p;
            }
            if (p.NewMasterySelections is { Count: > 0 })
            {
                mergedMasteries = new Dictionary<int, int>(character.MasterySelections);
                foreach (var (nid, eid) in p.NewMasterySelections)
                    mergedMasteries[nid] = eid;
                masterySource = p;
            }
            if (p.AddedSecondaryGroups is { Count: > 0 })
            {
                foreach (var g in p.AddedSecondaryGroups)
                    mergedUtilities.Add((g, p));
            }
        }

        var equippedBySlot = character.EquippedItems
            .GroupBy(i => i.Slot, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // 1. GEAR SWAPS
        var seenSourceCost = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (slot, (newUnique, src)) in mergedGear)
        {
            string oldLabel = "(Empty slot)";
            if (equippedBySlot.TryGetValue(slot, out var eq) && !string.IsNullOrWhiteSpace(eq.Name))
            {
                oldLabel = !string.IsNullOrWhiteSpace(eq.BaseType)
                    && !eq.Name.Equals(eq.BaseType, StringComparison.OrdinalIgnoreCase)
                    ? $"{eq.Name} ({eq.BaseType})"
                    : eq.Name;
            }
            bool isMultiChangeSrc = src.Kind is PerturbationKind.CoupledUniquePair or PerturbationKind.JointPackage;
            string costText = seenSourceCost.Add(src.Id)
                ? (isMultiChangeSrc ? $"{FormatCost(src.ChaosCost, src.RegretCost, divineRate)} total" : FormatCost(src.ChaosCost, 0, divineRate))
                : "Included";

            diffs.Add(new CharacterDiffItem
            {
                Section = "GEAR",
                BadgeText = "GEAR",
                KindTag = "Unique",
                SlotLabel = slot,
                OldText = oldLabel,
                NewText = newUnique,
                CostText = costText,
                WarningText = src.NeedsRebalance ? src.SafetyShortText : ""
            });
        }

        // 1b. MAIN ACTIVE SKILL GEM SWAP
        if (!string.IsNullOrWhiteSpace(mergedActiveSkill) && activeSkillSource is not null
            && !mergedActiveSkill.Equals(character.MainSkillName, StringComparison.OrdinalIgnoreCase))
        {
            string mainSlot = string.IsNullOrWhiteSpace(character.MainSkillSlot) ? "Main Links" : character.MainSkillSlot;
            bool isMulti = activeSkillSource.Kind == PerturbationKind.JointPackage || activeSkillSource.NewSupportNames is { Count: > 0 };
            string costText = seenSourceCost.Add(activeSkillSource.Id)
                ? (isMulti ? $"{FormatCost(activeSkillSource.ChaosCost, activeSkillSource.RegretCost, divineRate)} total" : FormatCost(activeSkillSource.ChaosCost, 0, divineRate))
                : "Included";

            diffs.Add(new CharacterDiffItem
            {
                Section = "GEMS",
                BadgeText = "SKILL",
                KindTag = "Skill",
                SlotLabel = $"{mainSlot} Main Skill",
                OldText = string.IsNullOrWhiteSpace(character.MainSkillName) ? "(None)" : character.MainSkillName,
                NewText = mergedActiveSkill,
                CostText = costText,
                WarningText = activeSkillSource.NeedsRebalance ? activeSkillSource.SafetyShortText : ""
            });
        }

        // 2. SUPPORT GEM SWAPS
        if (mergedSupports is not null && supportSource is not null)
        {
            var oldSups = character.MainSupportNames;
            var oldSet = new HashSet<string>(oldSups, StringComparer.OrdinalIgnoreCase);
            var newSet = new HashSet<string>(mergedSupports, StringComparer.OrdinalIgnoreCase);
            var removed = oldSups.Where(s => !newSet.Contains(s)).ToList();
            var added = mergedSupports.Where(s => !oldSet.Contains(s)).ToList();
            int pairCount = Math.Max(removed.Count, added.Count);
            string mainSlot = string.IsNullOrWhiteSpace(character.MainSkillSlot) ? "Main Links" : character.MainSkillSlot;

            for (int i = 0; i < pairCount; i++)
            {
                string oldG = i < removed.Count ? removed[i] : "(Empty socket)";
                string newG = i < added.Count ? added[i] : "(Removed)";
                bool isMulti = supportSource.Kind == PerturbationKind.JointPackage || pairCount > 1;
                string costText = seenSourceCost.Add(supportSource.Id)
                    ? (isMulti ? $"{FormatCost(supportSource.ChaosCost, 0, divineRate)} total" : FormatCost(supportSource.ChaosCost, 0, divineRate))
                    : "Included";

                diffs.Add(new CharacterDiffItem
                {
                    Section = "GEMS",
                    BadgeText = "GEM",
                    KindTag = "Skill",
                    SlotLabel = $"{mainSlot} Support",
                    OldText = oldG,
                    NewText = newG,
                    CostText = costText
                });
            }
        }

        // 3. AMULET ANOINT
        if (!string.IsNullOrWhiteSpace(mergedAnoint) && anointSource is not null
            && !mergedAnoint.Equals(character.AnointNotable, StringComparison.OrdinalIgnoreCase))
        {
            string costText = seenSourceCost.Add(anointSource.Id)
                ? FormatCost(anointSource.ChaosCost, 0, divineRate)
                : "Included";
            diffs.Add(new CharacterDiffItem
            {
                Section = "ANOINT",
                BadgeText = "ANOINT",
                KindTag = "Ascendancy",
                SlotLabel = "Amulet Anoint",
                OldText = string.IsNullOrWhiteSpace(character.AnointNotable) ? "(No Anoint)" : character.AnointNotable,
                NewText = mergedAnoint,
                CostText = costText
            });
        }

        // 4. UTILITY / AURA ADDITIONS
        foreach (var (grp, src) in mergedUtilities)
        {
            string links = grp.SupportGemNames.Count > 0
                ? $"{grp.SkillGemName} + {string.Join(" + ", grp.SupportGemNames)}"
                : grp.SkillGemName;
            string slotLabel = string.IsNullOrWhiteSpace(grp.Slot) ? "Utility Setup" : $"{grp.Slot} Utility";
            string costText = seenSourceCost.Add(src.Id)
                ? FormatCost(src.ChaosCost, 0, divineRate)
                : "Included";
            diffs.Add(new CharacterDiffItem
            {
                Section = "UTILITY",
                BadgeText = "UTILITY",
                KindTag = "ScalingAxis",
                SlotLabel = slotLabel,
                OldText = "",
                NewText = links,
                SubDetail = grp.IncludeInFullDPS ? "Included in Full DPS" : "Supportive buff / debuff",
                CostText = costText
            });
        }

        // 5. PASSIVE TREE RESPEC (human-readable Notable/Keystone names + small travel count)
        if (mergedTreeNodes is not null && treeSource is not null)
        {
            var oldIds = new HashSet<int>(character.AllocatedNodeIds);
            var newIds = new HashSet<int>(mergedTreeNodes);
            var removedIds = oldIds.Where(id => !newIds.Contains(id)).ToList();
            var addedIds = newIds.Where(id => !oldIds.Contains(id)).ToList();

            if (removedIds.Count > 0 || addedIds.Count > 0)
            {
                static string SummarizeNodes(List<int> ids, Func<int, (string Name, bool IsNotableOrKeystone)>? resolver)
                {
                    if (ids.Count == 0) return "";
                    var majors = new List<string>();
                    int smallCount = 0;
                    foreach (int id in ids)
                    {
                        var (name, isMajor) = resolver is not null ? resolver(id) : ($"Node #{id}", false);
                        if (isMajor) majors.Add(name);
                        else smallCount++;
                    }
                    if (majors.Count > 0 && smallCount > 0)
                        return $"{string.Join(", ", majors.Take(4))}{(majors.Count > 4 ? $" +{majors.Count - 4}" : "")} (+{smallCount} small)";
                    if (majors.Count > 0)
                        return $"{string.Join(", ", majors.Take(5))}{(majors.Count > 5 ? $" +{majors.Count - 5}" : "")}";
                    return $"{smallCount} small passive{(smallCount == 1 ? "" : "s")}";
                }

                int regrets = Math.Max(treeSource.RegretCost, removedIds.Count);
                string costText = seenSourceCost.Add(treeSource.Id)
                    ? FormatCost(0, regrets, divineRate)
                    : $"{regrets} Regrets";

                diffs.Add(new CharacterDiffItem
                {
                    Section = "TREE",
                    BadgeText = "TREE",
                    KindTag = "Keystone",
                    SlotLabel = $"Passive Tree (−{removedIds.Count} / +{addedIds.Count})",
                    OldText = SummarizeNodes(removedIds, nodeResolver),
                    NewText = SummarizeNodes(addedIds, nodeResolver),
                    CostText = costText
                });
            }
        }

        // 6. MASTERY SWAPS
        if (mergedMasteries is not null && masterySource is not null)
        {
            foreach (var (nodeId, newEffectId) in mergedMasteries)
            {
                bool hadOld = character.MasterySelections.TryGetValue(nodeId, out int oldEffectId);
                if (hadOld && oldEffectId == newEffectId) continue;

                var (newMasteryName, newDesc) = masteryResolver is not null
                    ? masteryResolver(newEffectId)
                    : ("Mastery", $"Effect #{newEffectId}");
                string oldDesc = hadOld
                    ? (masteryResolver is not null ? masteryResolver(oldEffectId).Description : $"Effect #{oldEffectId}")
                    : "(None selected)";

                string costText = seenSourceCost.Add(masterySource.Id)
                    ? FormatCost(0, Math.Max(1, masterySource.RegretCost), divineRate)
                    : "Included";

                diffs.Add(new CharacterDiffItem
                {
                    Section = "TREE",
                    BadgeText = "MASTERY",
                    KindTag = "Keystone",
                    SlotLabel = string.IsNullOrWhiteSpace(newMasteryName) ? "Passive Mastery" : newMasteryName,
                    OldText = Truncate(oldDesc, 72),
                    NewText = Truncate(newDesc, 72),
                    CostText = costText
                });
            }
        }

        return diffs;
    }

    /// <summary>
    /// Formats a clean plain-text trade shopping list &amp; passive respec checklist ready for clipboard copy.
    /// </summary>
    public static string BuildShoppingAndRespecChecklist(
        ImportedCharacterInfo character,
        PoBEvalResult baseEval,
        PoBEvalResult afterEval,
        IReadOnlyList<BuildPerturbation> activeChanges,
        IReadOnlyList<CharacterDiffItem> diffs,
        double divineRate = 150.0)
    {
        static string Fmt(double v) =>
            v >= 1_000_000 ? $"{v / 1_000_000.0:0.##}M" :
            v >= 1_000 ? $"{v / 1_000.0:0.#}k" : $"{v:0}";

        double dDps = baseEval.CombinedDps > 1 ? (afterEval.CombinedDps / baseEval.CombinedDps - 1.0) * 100.0 : 0;
        double dEhp = baseEval.EffectiveHealthPool > 1 ? (afterEval.EffectiveHealthPool / baseEval.EffectiveHealthPool - 1.0) * 100.0 : 0;
        double totChaos = activeChanges.Sum(c => c.ChaosCost);
        int totRegrets = activeChanges.Sum(c => c.RegretCost);
        string costStr = totChaos <= 0.5 ? "Free"
            : totChaos >= divineRate ? $"{totChaos / Math.Max(1.0, divineRate):0.#}d ({totChaos:N0}c)"
            : $"{totChaos:N0}c";

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"=== PoE Drafter Upgrade Checklist — {character.SummaryBadge} ({character.MainSkillName}) ===");
        sb.AppendLine($"PoB Full DPS: {Fmt(baseEval.CombinedDps)} -> {Fmt(afterEval.CombinedDps)} ({dDps:+0.0;-0.0;0.0}%)");
        sb.AppendLine($"Effective HP: {Fmt(baseEval.EffectiveHealthPool)} -> {Fmt(afterEval.EffectiveHealthPool)} ({dEhp:+0.0;-0.0;0.0}%)");
        sb.AppendLine($"Total Budget: {costStr} | Orbs of Regret: {totRegrets}");
        sb.AppendLine();
        foreach (var d in diffs)
        {
            string tag = $"[{d.BadgeText}]";
            string change = d.HasOld ? $"{d.OldText} -> {d.NewText}" : $"+ {d.NewText}";
            string cost = d.HasCost ? $" ({d.CostText})" : "";
            sb.AppendLine($"{tag,-9} {d.SlotLabel}: {change}{cost}");
        }
        return sb.ToString().TrimEnd();
    }

    public static string GetBaseSkillStem(string skillName)
    {
        if (string.IsNullOrWhiteSpace(skillName)) return "";
        int ofIdx = skillName.IndexOf(" of ", StringComparison.OrdinalIgnoreCase);
        return ofIdx > 0 ? skillName[..ofIdx].Trim() : skillName.Trim();
    }

    private static double EstimateActiveSkillChaosPrice(ActiveSkillInfo skill)
    {
        if (skill.ChaosPrice > 0.5) return skill.ChaosPrice;
        return skill.Name.Contains(" of ", StringComparison.OrdinalIgnoreCase) ? 20.0 : 2.0;
    }

    /// <summary>
    /// Selects the highest-synergy weapon- &amp; archetype-compatible active skill gems (prioritizing
    /// all Transfigured variants of the character's current skill first, followed by same-weapon /
    /// same-delivery / same-damage-channel active skills).
    /// </summary>
    public static List<ActiveSkillInfo> SelectCompatibleActiveSkillCandidates(
        ImportedCharacterInfo character,
        ActiveSkillInfo currentSkill,
        IReadOnlyList<ActiveSkillInfo> allActiveSkills,
        double maxBudgetChaos,
        int maxCount = 24)
    {
        if (currentSkill.IsItemGranted || allActiveSkills.Count == 0)
            return new List<ActiveSkillInfo>();

        string curName = string.IsNullOrWhiteSpace(character.MainSkillName) ? currentSkill.Name : character.MainSkillName;
        string curStem = GetBaseSkillStem(curName);
        string wepCat = character.WeaponBaseCategory ?? "";
        bool hasKnownWeapon = !string.IsNullOrWhiteSpace(wepCat)
            && !wepCat.Equals("None", StringComparison.OrdinalIgnoreCase)
            && !wepCat.Equals("Spell", StringComparison.OrdinalIgnoreCase);
        bool curIsAttack = currentSkill.IsAttack && !currentSkill.IsSpell;
        bool curIsSpell = currentSkill.IsSpell && !currentSkill.IsAttack;

        var curTags = new HashSet<string>(currentSkill.Tags, StringComparer.OrdinalIgnoreCase);
        var scored = new List<(ActiveSkillInfo Skill, double Score)>();

        foreach (var cand in allActiveSkills)
        {
            if (string.IsNullOrWhiteSpace(cand.Name)) continue;
            if (cand.Name.Equals(curName, StringComparison.OrdinalIgnoreCase)) continue;
            if (cand.IsItemGranted) continue;
            if (cand.IsMinion != currentSkill.IsMinion) continue;
            if (cand.IsRetaliation && !currentSkill.IsRetaliation) continue;

            // Keep Attack builds searching Attack skills and Spell builds searching Spell skills
            if (curIsAttack && !cand.IsAttack) continue;
            if (curIsSpell && !cand.IsSpell) continue;

            // For attack skills, strictly respect the character's equipped Weapon 1 class
            if (cand.IsAttack && cand.AllowedWeaponTypes.Count > 0 && hasKnownWeapon)
            {
                bool wepMatch = cand.AllowedWeaponTypes.Any(wt =>
                    wepCat.Contains(wt, StringComparison.OrdinalIgnoreCase)
                    || wt.Contains(wepCat, StringComparison.OrdinalIgnoreCase));
                if (!wepMatch) continue;
            }
            if (cand.IsAttack && hasKnownWeapon
                && wepCat.Contains("Bow", StringComparison.OrdinalIgnoreCase)
                && cand.AllowedWeaponTypes.Count > 0
                && !cand.AllowedWeaponTypes.Any(wt => wt.Contains("Bow", StringComparison.OrdinalIgnoreCase)))
                continue;

            double price = EstimateActiveSkillChaosPrice(cand);
            if (price > maxBudgetChaos) continue;

            double score = 0.0;
            bool sameFamily = GetBaseSkillStem(cand.Name).Equals(curStem, StringComparison.OrdinalIgnoreCase);
            if (sameFamily) score += 1000.0; // Always include all Transfigured / sister variants!

            if (cand.IsDoT == currentSkill.IsDoT) score += 25.0;
            if (cand.IsProjectile == currentSkill.IsProjectile) score += 15.0;
            if (cand.IsMelee == currentSkill.IsMelee) score += 15.0;
            if (cand.IsArea == currentSkill.IsArea) score += 10.0;

            foreach (var t in cand.Tags)
            {
                if (curTags.Contains(t))
                    score += 14.0;
            }

            // Slight preference for same gem color (matches existing socket colors!)
            if (cand.Color > 0 && cand.Color == currentSkill.Color)
                score += 6.0;

            scored.Add((cand, score));
        }

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Skill.ChaosPrice)
            .Take(maxCount)
            .Select(x => x.Skill)
            .ToList();
    }
}
