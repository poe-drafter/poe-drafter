using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PoESlotOptimizer.Core.Models;

public enum OptimizerChipCategory
{
    Gear = 0,
    Support = 1,
    Tree = 2,
    Anoint = 3,
    Keystone = 4,
    Utility = 5,
    ActiveSkill = 6
}

/// <summary>
/// Pre-filled, toggleable Lock/Unlock chip in Build Optimizer.
/// Clicking dims/greys-out the chip (IsLocked = false) instead of deleting it so players can
/// dynamically re-lock or unlock pieces to control exactly what the optimizer perturbs.
/// </summary>
public sealed class OptimizerToggleChip : INotifyPropertyChanged
{
    private bool _isLocked = true;

    public OptimizerChipCategory Category { get; init; }
    public ArchetypeChipKind ColorKind { get; init; }
    public string Key { get; init; } = "";            // Gear slot name ("Weapon 1"), support name, keystone name, or "Tree"/"Anoint"/"Utility"
    public string DisplayLabel { get; init; } = "";
    public string SubLabel { get; init; } = "";
    public string Detail { get; init; } = "";
    public int SupportIndex { get; init; } = -1;

    public string KindTag => ColorKind.ToString();

    public bool IsLocked
    {
        get => _isLocked;
        set
        {
            if (_isLocked == value) return;
            _isLocked = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsUnlocked));
            OnPropertyChanged(nameof(LockIcon));
            OnPropertyChanged(nameof(TooltipText));
        }
    }

    public bool IsUnlocked => !_isLocked;
    public string LockIcon => _isLocked ? "Locked" : "Unlocked";

    public string TooltipText =>
        (_isLocked ? "Locked (kept as-is) — click to unlock for upgrades" : "Unlocked — click to lock")
        + (string.IsNullOrWhiteSpace(Detail) ? "" : $"\n{Detail}");

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public enum PerturbationKind
{
    SupportSwap = 0,
    AwakenedGem = 1,
    UniqueSwap = 2,
    CoupledUniquePair = 3,
    AnointSwap = 4,
    TreeRespec = 5,
    MasterySwap = 6,
    UtilityAdd = 7,
    JointPackage = 8,
    ActiveSkillSwap = 9
}

/// <summary>
/// A concrete, PoB-verified perturbation suggested by Build Optimizer with exact Δ DPS%, Δ EHP%,
/// live poe.ninja cost, Regret Orb cost, and an interactive Apply checkbox for cumulative stacking.
/// </summary>
public sealed class BuildPerturbation : INotifyPropertyChanged
{
    private bool _isApplied;

    public string Id { get; init; } = "";
    public PerturbationKind Kind { get; init; }
    public ArchetypeChipKind ColorKind { get; init; }
    public string CategoryBadge { get; init; } = "";
    public string ConflictGroup { get; init; } = ""; // e.g., "Slot:Gloves", "Support:2", "Tree", "Anoint", "Utility:Mark"
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";

    public double DeltaDpsPct { get; init; }
    public double DeltaEhpPct { get; init; }
    public double NewDps { get; init; }
    public double NewEhp { get; init; }
    public double NewSurvivabilityScore { get; init; }
    public double ChaosCost { get; init; }
    public double DivineCost { get; init; }
    public int RegretCost { get; init; }
    public double RoiScore { get; init; }
    public bool IsParetoOptimal { get; set; }
    public bool NeedsRebalance { get; init; }
    public string FeasibilityNote { get; init; } = "Clean";

    // Exact PoB perturbation payload (applied cumulatively when IsApplied == true)
    public string? NewActiveSkillName { get; init; }
    public Dictionary<string, string>? OverrideUniqueRawBySlot { get; init; }
    public Dictionary<string, string>? OverrideUniqueNameBySlot { get; init; }
    public List<string>? NewSupportNames { get; init; }
    public string? NewAnointNotable { get; init; }
    public List<int>? NewTreeNodeIds { get; init; }
    public Dictionary<int, int>? NewMasterySelections { get; init; }
    public List<SecondarySkillGroupRequest>? AddedSecondaryGroups { get; init; }

    /// <summary>
    /// Full live PoB evaluation result for instant 0 ms hover/selection ghost preview in View B.
    /// </summary>
    public PoBEvalResult? PreviewEval { get; init; }

    /// <summary>Proportional inline micro-bar widths (px) normalized across the ranked suggestions list.</summary>
    public double DpsBarWidth { get; set; }
    public double EhpBarWidth { get; set; }

    public string KindTag => ColorKind.ToString();
    public string DpsDeltaTag => DeltaDpsPct >= 0.1 ? "Pos" : DeltaDpsPct <= -0.1 ? "Neg" : "Neutral";
    public string EhpDeltaTag => DeltaEhpPct >= 0.5 ? "Pos" : DeltaEhpPct <= -0.5 ? "Neg" : "Neutral";
    public string SafetyTag => NeedsRebalance ? "Warn" : "Safe";
    public string SafetyShortText => NeedsRebalance
        ? FeasibilityNote.Replace("⚠ Rebalance: ", "", StringComparison.Ordinal).Replace("Rebalance: ", "", StringComparison.Ordinal)
        : "Safe";

    public string FilterCategory => Kind switch
    {
        PerturbationKind.UniqueSwap or PerturbationKind.CoupledUniquePair => "Gear",
        PerturbationKind.SupportSwap or PerturbationKind.AwakenedGem or PerturbationKind.ActiveSkillSwap => "Gems",
        PerturbationKind.TreeRespec or PerturbationKind.MasterySwap or PerturbationKind.AnointSwap or PerturbationKind.UtilityAdd => "Tree",
        PerturbationKind.JointPackage => "Joint",
        _ => "Gear"
    };

    public bool IsApplied
    {
        get => _isApplied;
        set
        {
            if (_isApplied == value) return;
            _isApplied = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ApplyButtonLabel));
        }
    }

    public string ApplyButtonLabel => _isApplied ? "Applied" : "Apply";

    public string DeltaDpsDisplay => $"{DeltaDpsPct:+0.0;-0.0;0.0}%";
    public string DeltaEhpDisplay => Math.Abs(DeltaEhpPct) < 0.1 ? "—" : $"{DeltaEhpPct:+0.0;-0.0;0.0}%";
    public string CostDisplay =>
        ChaosCost <= 0.5 ? "Free" :
        DivineCost >= 1.0 ? $"{DivineCost:0.#}d" : $"{ChaosCost:0}c";
    public string RegretDisplay => RegretCost <= 0 ? "—" : $"{RegretCost}";
    public string ParetoBadge => IsParetoOptimal ? "Best" : "";

    public string FullTooltip =>
        $"{(IsParetoOptimal ? "Best Value  ·  " : "")}{CategoryBadge}: {Title}\n{Detail}\nDPS: {DeltaDpsDisplay} ({NewDps:N0})  ·  eHP: {DeltaEhpDisplay} ({NewEhp:N0})\nCost: {CostDisplay}  ·  Regrets: {RegretCost}  ·  {FeasibilityNote}";

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class BuildOptimizerOptions
{
    public bool UseMaxBudget { get; set; } = false;
    public double MaxBudgetChaos { get; set; } = 1500.0;
    public int RegretBudget { get; set; } = 12;
    public bool ProtectResistsAndEhp { get; set; } = true;
    public bool ExcludeAwakenedGems { get; set; } = false;
    public bool HideScarceItems { get; set; } = true;
    public int MinListingCount { get; set; } = 10;
    public PoBConfigState PoBConfig { get; set; } = new();
}

public sealed class BuildOptimizationRunResult
{
    public PoBEvalResult BaselineEval { get; init; } = new();
    public List<BuildPerturbation> Suggestions { get; init; } = new();
    public int EvaluatedCandidates { get; init; }
    public int FilteredByProtectCount { get; init; }
    public string? DiagnosticNote { get; init; }
    public double ElapsedSeconds { get; init; }
}

/// <summary>
/// One structured Before -> After change entry rendered in View B's Live Character Diff Inspector
/// (Gear swaps, Support gem re-links, Amulet Anoint, Utility groups, and Passive Tree / Mastery respecs).
/// </summary>
public sealed class CharacterDiffItem
{
    public string Section { get; init; } = "";
    public string BadgeText { get; init; } = "";
    public string KindTag { get; init; } = "Unique";
    public string SlotLabel { get; init; } = "";
    public string OldText { get; init; } = "";
    public string NewText { get; init; } = "";
    public string SubDetail { get; init; } = "";
    public string CostText { get; init; } = "";
    public string WarningText { get; init; } = "";

    public bool HasOld => !string.IsNullOrWhiteSpace(OldText);
    public bool HasNew => !string.IsNullOrWhiteSpace(NewText);
    public bool HasSubDetail => !string.IsNullOrWhiteSpace(SubDetail);
    public bool HasCost => !string.IsNullOrWhiteSpace(CostText);
    public bool HasWarning => !string.IsNullOrWhiteSpace(WarningText);

    public string TooltipText =>
        $"{SlotLabel}"
        + (HasOld ? $"\n− Remove: {OldText}" : "")
        + (HasNew ? $"\n+ Add: {NewText}" : "")
        + (HasSubDetail ? $"\n{SubDetail}" : "")
        + (HasCost ? $"\nCost: {CostText}" : "")
        + (HasWarning ? $"\n{WarningText}" : "");
}
