using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PoESlotOptimizer.App.Services;
using PoESlotOptimizer.Core.Algebra;
using PoESlotOptimizer.Core.Economy;
using PoESlotOptimizer.Core.Engine;
using PoESlotOptimizer.Core.Models;
using PoESlotOptimizer.Core.PoB;

namespace PoESlotOptimizer.App.ViewModels;

public sealed record ConstraintChip(string Key, string Label);

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly EconomyRepository _economyRepo;
    private readonly EvalCacheRepository _evalCache;
    private readonly PoeNinjaClient _ninjaClient;
    private readonly UiPreferences _uiPrefs;
    private PoBWorkerPool? _pobPool;
    private SlotOptimizerEngine? _optimizer;
    private BuildOptimizerEngine? _buildOptimizer;
    private StatCouplingCategory? _algebraicCategory;
    private PoBCatalog? _catalog;
    private EconomySnapshot? _currentEconomy;
    private CancellationTokenSource? _activeCts;
    private CancellationTokenSource? _skillFilterDebounceCts;
    private CancellationTokenSource? _priceSearchDebounceCts;
    private CancellationTokenSource? _maxBudgetDebounceCts;

    private List<EvaluatedBuild> _finderBuilds = new(); // Open-ended Build Finder sweep (persisted in SQLite)
    private List<EvaluatedBuild> _planBuilds = new();   // Active Build Plan results (isolated from open-ended sweep)
    private List<EvaluatedBuild> _allBuilds = new();    // Currently displayed build set in Build Finder

    public bool UseInputDebounce { get; set; } = true;
    public event Action<bool>? ChartNeedsRefresh;
    public event Action<bool>? OptimizerChartNeedsRefresh;
    public event Action<bool>? ThemeChanged;

    // -------------------------------------------------------------------------
    // Theme
    // -------------------------------------------------------------------------
    [ObservableProperty] private bool _isDarkTheme = true;
    [ObservableProperty] private string _themeToggleLabel = "Light Mode";

    // -------------------------------------------------------------------------
    // Status & Engine State
    // -------------------------------------------------------------------------
    [ObservableProperty] private string _statusMessage = "Starting Path of Building engine...";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshEconomyCommand))]
    [NotifyCanExecuteChangedFor(nameof(UnifiedOptimizeCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunOptimizationCommand))]
    [NotifyCanExecuteChangedFor(nameof(DraftFromWorkbenchCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunBuildOptimizerCommand))]
    [NotifyCanExecuteChangedFor(nameof(DraftFromLockedChipsCommand))]
    [NotifyCanExecuteChangedFor(nameof(SendSelectedBuildToOptimizerCommand))]
    [NotifyCanExecuteChangedFor(nameof(LoadSelectedSnapshotCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearEvalCacheCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelOperationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportPoBCharacterCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearImportedCharacterCommand))]
    private bool _isBusy = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshEconomyCommand))]
    [NotifyCanExecuteChangedFor(nameof(UnifiedOptimizeCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunOptimizationCommand))]
    [NotifyCanExecuteChangedFor(nameof(DraftFromWorkbenchCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunBuildOptimizerCommand))]
    [NotifyCanExecuteChangedFor(nameof(DraftFromLockedChipsCommand))]
    [NotifyCanExecuteChangedFor(nameof(SendSelectedBuildToOptimizerCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportPoBCharacterCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearImportedCharacterCommand))]
    private bool _isEngineReady;

    // Active Main Tab (0 = Drafter [Unified Finder + Planner + Optimizer], 1 = Config & Prices)
    [ObservableProperty] private int _selectedTabIndex;

    [ObservableProperty] private bool _hasLiveEconomy;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private bool _isProgressIndeterminate;
    [ObservableProperty] private bool _showProgressBar;
    [ObservableProperty] private string _activityElapsedText = "";
    [ObservableProperty] private string _catalogSummary = "Starting engine...";
    [ObservableProperty] private string _economySummary = "No league prices loaded — click Refresh Prices";
    [ObservableProperty] private string _divineRateText = "1 Div = 150c (unloaded)";
    [ObservableProperty] private string _cooldownNote = "Prices not loaded";
    [ObservableProperty] private string _priceFreshnessTooltip = "Click Refresh Prices to fetch current league prices from poe.ninja";

    // About, Updates & Acknowledgements
    public UiPreferences Preferences => _uiPrefs;
    public string AppVersionDisplay { get; }
    [ObservableProperty] private string _aboutPoBVersionText = "Path of Building Community 3.30";
    [ObservableProperty] private bool _isUpdateAvailable;
    [ObservableProperty] private bool _isCheckingForUpdates;
    [ObservableProperty] private string _updateButtonLabel = "Update Available";
    [ObservableProperty] private string _updateStatusText = "Not checked yet";
    public string LatestReleaseUrl { get; private set; } = PoESlotOptimizer.Core.Services.UpdateCheckerService.ReleasesPageUrl;

    /// <summary>
    /// Formats self-explanatory price freshness text and hover tooltip for the footer bar.
    /// </summary>
    public static (string FooterText, string TooltipText) FormatPriceFreshness(
        DateTime? fetchedAtUtc,
        TimeSpan cooldownRemaining,
        bool canRefresh,
        DateTime nowUtc)
    {
        if (fetchedAtUtc is null)
            return ("Prices not loaded", "Click Refresh Prices to fetch current league prices from poe.ninja");

        TimeSpan age = nowUtc - fetchedAtUtc.Value;
        if (age < TimeSpan.Zero) age = TimeSpan.Zero;

        string ageText = age.TotalMinutes < 1.0 ? "just now"
            : age.TotalMinutes < 60.0 ? $"{(int)age.TotalMinutes}m ago"
            : age.TotalHours < 24.0 ? $"{(int)age.TotalHours}h ago"
            : fetchedAtUtc.Value.ToLocalTime().ToString("MMM d");

        string footer = $"Prices: {ageText}";
        string tip = canRefresh
            ? $"poe.ninja prices updated {ageText} · ready to refresh"
            : $"poe.ninja prices updated {ageText} · next refresh in {Math.Max(1, (int)Math.Ceiling(cooldownRemaining.TotalMinutes))} min";
        return (footer, tip);
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (IsCheckingForUpdates) return;
        IsCheckingForUpdates = true;
        UpdateStatusText = "Checking GitHub releases...";
        try
        {
            var res = await PoESlotOptimizer.Core.Services.UpdateCheckerService.CheckForUpdatesAsync(AppVersionDisplay);
            IsUpdateAvailable = res.UpdateAvailable;
            LatestReleaseUrl = res.ReleaseUrl;
            UpdateStatusText = res.StatusText;
            if (res.UpdateAvailable)
                UpdateButtonLabel = $"Update v{res.LatestVersion}";
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    // Hardware Performance Profile (persisted in UiPreferences)
    public ObservableCollection<string> PerformanceProfileOptions { get; } = new([
        "Auto (Recommended)",
        "Quiet",
        "Max Speed"
    ]);
    [ObservableProperty] private string _selectedPerformanceProfile = "Auto (Recommended)";
    [ObservableProperty] private string _hardwareSummaryText = "";

    private System.Diagnostics.Stopwatch? _activityStopwatch;
    private CancellationTokenSource? _elapsedTimerCts;

    private static PerformanceProfile ParsePerformanceProfile(string? label) => (label ?? "").Trim() switch
    {
        "Quiet" => PerformanceProfile.Quiet,
        "Max Speed" or "MaxSpeed" => PerformanceProfile.MaxSpeed,
        _ => PerformanceProfile.Auto
    };

    private static string FormatPerformanceProfile(PerformanceProfile p) => p switch
    {
        PerformanceProfile.Quiet => "Quiet",
        PerformanceProfile.MaxSpeed => "Max Speed",
        _ => "Auto (Recommended)"
    };

    partial void OnSelectedPerformanceProfileChanged(string value)
    {
        var prof = ParsePerformanceProfile(value);
        _uiPrefs.PerformanceProfile = prof.ToString();
        _uiPrefs.Save();
        if (_pobPool is not null)
        {
            _pobPool.CpuScheduler.Profile = prof;
            HardwareSummaryText = _pobPool.CpuScheduler.HardwareSummary;
        }
        else
        {
            int w = DynamicCpuScheduler.ComputeOptimalWorkerCount(profile: prof);
            HardwareSummaryText = new DynamicCpuScheduler(w, profile: prof).HardwareSummary;
        }
    }

    // -------------------------------------------------------------------------
    // Economy & League Controls
    // -------------------------------------------------------------------------
    public ObservableCollection<string> AvailableLeagues { get; } = new(["Covens", "Hardcore Covens", "Standard", "Hardcore"]);
    [ObservableProperty] private string _selectedLeague = "Covens";
    [ObservableProperty] private bool _forceEconomyRefresh;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPriceSearch))]
    private string? _priceSearchQuery = "";
    public bool HasPriceSearch => !string.IsNullOrWhiteSpace(PriceSearchQuery);
    public ObservableCollection<string> PriceSearchSuggestions { get; } = new();

    public ObservableCollection<SnapshotSummary> SnapshotHistory { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadSelectedSnapshotCommand))]
    private SnapshotSummary? _selectedSnapshotSummary;

    public ObservableCollection<PriceEntry> FilteredPrices { get; } = new();

    // -------------------------------------------------------------------------
    // Optimization Controls & Results (decimal? for Avalonia 11 NumericUpDown!)
    // -------------------------------------------------------------------------
    public ObservableCollection<string> Archetypes { get; } = new(["All", "Attack (Melee)", "Attack (Proj)", "Attack", "Spell", "Spell (DoT)", "Minion"]);
    [ObservableProperty] private string _selectedArchetype = "All";

    // -------------------------------------------------------------------------
    // Faceted Table & Lagrangian Draft Constraints (v0.38.0)
    // -------------------------------------------------------------------------
    public ObservableCollection<ConstraintChip> ActiveConstraintChips { get; } = new();

    public ObservableCollection<string> MinDpsOptions { get; } = new(["Any DPS", "1M+ DPS", "5M+ DPS", "10M+ DPS", "20M+ DPS", "50M+ DPS"]);
    public ObservableCollection<string> MinEhpOptions { get; } = new(["Any eHP", "25k+ eHP", "50k+ eHP", "100k+ eHP", "200k+ eHP"]);
    public ObservableCollection<string> MinPhysHitOptions { get; } = new(["Any Phys Hit", "10k+ Phys", "15k+ Phys", "25k+ Phys", "40k+ Phys"]);

    [ObservableProperty] private string _selectedMinDpsOption = "Any DPS";
    [ObservableProperty] private string _selectedMinEhpOption = "Any eHP";
    [ObservableProperty] private string _selectedMinPhysHitOption = "Any Phys Hit";
    [ObservableProperty] private bool _filterFreezeImmune;
    [ObservableProperty] private bool _filterShockImmune;
    [ObservableProperty] private bool _filterIgniteImmune;
    [ObservableProperty] private bool _filterStunImmune;
    [ObservableProperty] private bool _filterCorruptedBloodImmune;
    [ObservableProperty] private bool _filterBleedImmune;
    [ObservableProperty] private bool _filterPoisonImmune;
    [ObservableProperty] private bool _filterSpellSuppressCap;
    [ObservableProperty] private bool _filterCappedRes;
    [ObservableProperty] private bool _filterChaosResPositive;
    [ObservableProperty] private bool _applyConstraintsToDraft = true;

    private bool _suppressConstraintRefresh;

    public bool FilterFullEleAilmentImmune
    {
        get => FilterFreezeImmune && FilterShockImmune && FilterIgniteImmune;
        set
        {
            if (FilterFreezeImmune == value && FilterShockImmune == value && FilterIgniteImmune == value) return;
            _suppressConstraintRefresh = true;
            try
            {
                FilterFreezeImmune = value;
                FilterShockImmune = value;
                FilterIgniteImmune = value;
            }
            finally
            {
                _suppressConstraintRefresh = false;
            }
            OnPropertyChanged(nameof(FilterFullEleAilmentImmune));
            OnConstraintsChanged();
        }
    }

    public bool HasActiveConstraints => ActiveConstraintChips.Count > 0;
    public string ConstraintsButtonLabel => ActiveConstraintChips.Count > 0 ? $"Immunities & Caps ({ActiveConstraintChips.Count}) ▾" : "Immunities & Caps ▾";

    partial void OnSelectedMinDpsOptionChanged(string value) => OnConstraintsChanged();
    partial void OnSelectedMinEhpOptionChanged(string value) => OnConstraintsChanged();
    partial void OnSelectedMinPhysHitOptionChanged(string value) => OnConstraintsChanged();
    partial void OnFilterFreezeImmuneChanged(bool value) { OnPropertyChanged(nameof(FilterFullEleAilmentImmune)); OnConstraintsChanged(); }
    partial void OnFilterShockImmuneChanged(bool value) { OnPropertyChanged(nameof(FilterFullEleAilmentImmune)); OnConstraintsChanged(); }
    partial void OnFilterIgniteImmuneChanged(bool value) { OnPropertyChanged(nameof(FilterFullEleAilmentImmune)); OnConstraintsChanged(); }
    partial void OnFilterStunImmuneChanged(bool value) => OnConstraintsChanged();
    partial void OnFilterCorruptedBloodImmuneChanged(bool value) => OnConstraintsChanged();
    partial void OnFilterBleedImmuneChanged(bool value) => OnConstraintsChanged();
    partial void OnFilterPoisonImmuneChanged(bool value) => OnConstraintsChanged();
    partial void OnFilterSpellSuppressCapChanged(bool value) => OnConstraintsChanged();
    partial void OnFilterCappedResChanged(bool value) => OnConstraintsChanged();
    partial void OnFilterChaosResPositiveChanged(bool value) => OnConstraintsChanged();

    private static double? ParseMinDpsOption(string? s) => s switch
    {
        "1M+ DPS" => 1_000_000.0,
        "5M+ DPS" => 5_000_000.0,
        "10M+ DPS" => 10_000_000.0,
        "20M+ DPS" => 20_000_000.0,
        "50M+ DPS" => 50_000_000.0,
        _ => null
    };

    private static double? ParseMinEhpOption(string? s) => s switch
    {
        "25k+ eHP" => 25_000.0,
        "50k+ eHP" => 50_000.0,
        "100k+ eHP" => 100_000.0,
        "200k+ eHP" => 200_000.0,
        _ => null
    };

    private static double? ParseMinPhysHitOption(string? s) => s switch
    {
        "10k+ Phys" => 10_000.0,
        "15k+ Phys" => 15_000.0,
        "25k+ Phys" => 25_000.0,
        "40k+ Phys" => 40_000.0,
        _ => null
    };

    public BuildConstraints BuildCurrentConstraints() => new()
    {
        MinDps = ParseMinDpsOption(SelectedMinDpsOption),
        MinEhp = ParseMinEhpOption(SelectedMinEhpOption),
        MinPhysMaxHit = ParseMinPhysHitOption(SelectedMinPhysHitOption),
        RequireFreezeImmune = FilterFreezeImmune,
        RequireShockImmune = FilterShockImmune,
        RequireIgniteImmune = FilterIgniteImmune,
        RequireStunImmune = FilterStunImmune,
        RequireCorruptedBloodImmune = FilterCorruptedBloodImmune,
        RequireBleedImmune = FilterBleedImmune,
        RequirePoisonImmune = FilterPoisonImmune,
        RequireSpellSuppressCap = FilterSpellSuppressCap,
        RequireCappedRes = FilterCappedRes,
        RequireChaosResPositive = FilterChaosResPositive,
        ApplyToNextDraft = ApplyConstraintsToDraft
    };

    private void RebuildConstraintChips()
    {
        ActiveConstraintChips.Clear();
        if (ParseMinDpsOption(SelectedMinDpsOption) is not null)
            ActiveConstraintChips.Add(new("MinDps", SelectedMinDpsOption));
        if (ParseMinEhpOption(SelectedMinEhpOption) is not null)
            ActiveConstraintChips.Add(new("MinEhp", SelectedMinEhpOption));
        if (ParseMinPhysHitOption(SelectedMinPhysHitOption) is not null)
            ActiveConstraintChips.Add(new("MinPhys", SelectedMinPhysHitOption));

        if (FilterFullEleAilmentImmune)
        {
            ActiveConstraintChips.Add(new("FullEle", "Full Ele Immune"));
        }
        else
        {
            if (FilterFreezeImmune) ActiveConstraintChips.Add(new("Freeze", "Freeze Immune"));
            if (FilterShockImmune) ActiveConstraintChips.Add(new("Shock", "Shock Immune"));
            if (FilterIgniteImmune) ActiveConstraintChips.Add(new("Ignite", "Ignite Immune"));
        }
        if (FilterStunImmune) ActiveConstraintChips.Add(new("Stun", "Stun Immune"));
        if (FilterCorruptedBloodImmune) ActiveConstraintChips.Add(new("CB", "CB Immune"));
        if (FilterBleedImmune) ActiveConstraintChips.Add(new("Bleed", "Bleed Immune"));
        if (FilterPoisonImmune) ActiveConstraintChips.Add(new("Poison", "Poison Immune"));
        if (FilterSpellSuppressCap) ActiveConstraintChips.Add(new("Suppress", "100% Suppress"));
        if (FilterCappedRes) ActiveConstraintChips.Add(new("Res", "Capped Res"));
        if (FilterChaosResPositive) ActiveConstraintChips.Add(new("Chaos", "Chaos ≥0% / CI"));

        OnPropertyChanged(nameof(HasActiveConstraints));
        OnPropertyChanged(nameof(ConstraintsButtonLabel));
    }

    private void OnConstraintsChanged()
    {
        if (_suppressConstraintRefresh) return;
        RebuildConstraintChips();
        ApplyBuildFilters();
    }

    [RelayCommand]
    private void RemoveConstraintChip(string? key)
    {
        switch (key)
        {
            case "MinDps": SelectedMinDpsOption = "Any DPS"; break;
            case "MinEhp": SelectedMinEhpOption = "Any eHP"; break;
            case "MinPhys": SelectedMinPhysHitOption = "Any Phys Hit"; break;
            case "FullEle": FilterFullEleAilmentImmune = false; break;
            case "Freeze": FilterFreezeImmune = false; break;
            case "Shock": FilterShockImmune = false; break;
            case "Ignite": FilterIgniteImmune = false; break;
            case "Stun": FilterStunImmune = false; break;
            case "CB": FilterCorruptedBloodImmune = false; break;
            case "Bleed": FilterBleedImmune = false; break;
            case "Poison": FilterPoisonImmune = false; break;
            case "Suppress": FilterSpellSuppressCap = false; break;
            case "Res": FilterCappedRes = false; break;
            case "Chaos": FilterChaosResPositive = false; break;
        }
    }

    [RelayCommand]
    private void ClearConstraintFilters()
    {
        _suppressConstraintRefresh = true;
        try
        {
            SelectedMinDpsOption = "Any DPS";
            SelectedMinEhpOption = "Any eHP";
            SelectedMinPhysHitOption = "Any Phys Hit";
            FilterFreezeImmune = false;
            FilterShockImmune = false;
            FilterIgniteImmune = false;
            FilterStunImmune = false;
            FilterCorruptedBloodImmune = false;
            FilterBleedImmune = false;
            FilterPoisonImmune = false;
            FilterSpellSuppressCap = false;
            FilterCappedRes = false;
            FilterChaosResPositive = false;
        }
        finally
        {
            _suppressConstraintRefresh = false;
        }
        OnPropertyChanged(nameof(FilterFullEleAilmentImmune));
        OnConstraintsChanged();
    }
    public ObservableCollection<string> ChartAxisModes { get; } = new([
        "All-Rounder",
        "Chill Mapper",
        "Boss Rusher",
        "Tanky",
        "Scaling"
    ]);
    [ObservableProperty] private string _selectedChartAxisMode = "All-Rounder";
    public FrontierAxisMode ActiveFrontierAxisMode => SelectedChartAxisMode switch
    {
        "Chill Mapper" => FrontierAxisMode.ChillMapper,
        "Boss Rusher" => FrontierAxisMode.DpsVsCost,
        "Tanky" => FrontierAxisMode.DpsVsEhp,
        "Scaling" => FrontierAxisMode.ScalingVsDpsPerChaos,
        _ => FrontierAxisMode.AllRounder
    };
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSkillFilter))]
    private string? _skillFilterText = "";
    public bool HasSkillFilter => !string.IsNullOrWhiteSpace(SkillFilterText);
    public ObservableCollection<string> SkillFilterSuggestions { get; } = new();
    [ObservableProperty] private decimal? _maxSkillsToEvaluate = 400m;
    [ObservableProperty] private decimal _maxSkillsLimit = 500m;
    [ObservableProperty] private decimal? _maxUniqueSlots = 4m;
    [ObservableProperty] private bool _excludeAwakenedGems;
    [ObservableProperty] private bool _excludeExceptionalGems = true;
    [ObservableProperty] private bool _requireLivePrices = true;
    [ObservableProperty] private bool _hideScarceItems = true;
    [ObservableProperty] private bool _autoSolvePassiveTree = true;
    [ObservableProperty] private bool _buildAccuracy = true;
    [ObservableProperty] private bool _buildClear = true;
    [ObservableProperty] private bool _buildEhp = true;
    [ObservableProperty] private bool _enableFactorGraphCombos = true;
    [ObservableProperty] private bool _oneButtonOnly;
    [ObservableProperty] private bool _paretoOnly;

    // Baseline passive & opportunity-cost knobs (decimal? for Avalonia 11 NumericUpDown!)
    [ObservableProperty] private decimal? _baselineIncDamagePct = 250m;
    [ObservableProperty] private decimal? _baselineIncSpeedPct = 40m;
    [ObservableProperty] private decimal? _baselineIncCritPct = 200m;
    [ObservableProperty] private decimal? _baselineCritMultiPct = 100m;
    [ObservableProperty] private decimal? _slotTaxPct = 5.0m;
    [ObservableProperty] private decimal? _resistTaxPerPct = 0.25m;
    [ObservableProperty] private bool _useMaxBudget;
    [ObservableProperty] private decimal? _maxBudgetChaos = 1500m;

    // -------------------------------------------------------------------------
    // Archetype Finder & Guided Optimization Workbench
    // -------------------------------------------------------------------------
    private ArchetypeSeed? _activeArchetypeSeed;
    private readonly ArchetypeSeed _workbenchSeed = new();
    private List<DiscoveredArchetypeCluster> _allDiscoveredArchetypes = new();
    private Dictionary<string, ArchetypeChip> _pieceOptionByDisplay = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveArchetypeSeed))]
    private string _activeArchetypeBannerTitle = "";
    public bool HasActiveArchetypeSeed => _activeArchetypeSeed is { IsEmpty: false };
    public ObservableCollection<ArchetypeChip> ActiveArchetypeChips { get; } = new();

    public ObservableCollection<DiscoveredArchetypeCluster> DiscoveredArchetypes { get; } = new();
    [ObservableProperty] private DiscoveredArchetypeCluster? _selectedArchetypeCluster;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasArchetypeClusterSearch))]
    private string? _archetypeClusterSearch = "";
    public bool HasArchetypeClusterSearch => !string.IsNullOrWhiteSpace(ArchetypeClusterSearch);
    public ObservableCollection<string> ArchetypeClusterSearchSuggestions { get; } = new();

    public ObservableCollection<string> ArchetypeSortModes { get; } = new([
        "Proven DPS",
        "Best Value (DPS/c)",
        "Cheapest Core",
        "Most Proven Builds"
    ]);
    [ObservableProperty] private string _selectedArchetypeSortMode = "Proven DPS";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasArchetypePieceInput))]
    private string? _archetypePieceInput = "";
    public bool HasArchetypePieceInput => !string.IsNullOrWhiteSpace(ArchetypePieceInput);
    public ObservableCollection<ArchetypeSearchOption> ArchetypePieceOptions { get; } = new();

    public ObservableCollection<ArchetypeChip> WorkbenchChips { get; } = new();
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DraftFromWorkbenchCommand))]
    [NotifyPropertyChangedFor(nameof(ShowQuickArchetypeStarters))]
    [NotifyPropertyChangedFor(nameof(ShowDiscoveredCorePills))]
    [NotifyPropertyChangedFor(nameof(ShowPreDraftCoreHint))]
    [NotifyPropertyChangedFor(nameof(ShowPlanChipTray))]
    [NotifyPropertyChangedFor(nameof(UnifiedOptimizeButtonText))]
    [NotifyPropertyChangedFor(nameof(UnifiedModeBadgeText))]
    private bool _hasWorkbenchChips;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnifiedModeBadgeText))]
    private string _workbenchTitle = "Custom Build Plan";
    [ObservableProperty] private string _workbenchReplacementNote = "";
    [ObservableProperty] private bool _hasWorkbenchReplacementNote;
    [ObservableProperty] private string _workbenchNarrative = "Click a discovered core on the left — or search & pin any Unique, Keystone, Ascendancy, Scaling Axis, Delivery Loop, or Skill above.";
    [ObservableProperty] private string _workbenchCoreCostText = "Core Cost: Rares / <5c";

    public ObservableCollection<ArchetypeChip> CompanionUniques { get; } = new();
    public ObservableCollection<ArchetypeChip> CompanionMechanics { get; } = new();
    public ObservableCollection<ArchetypeChip> CompatibleArchetypeSkills { get; } = new();

    // -------------------------------------------------------------------------
    // PoB Character Import & PoB-Mirror Configuration Tab
    // -------------------------------------------------------------------------
    private ImportedCharacterInfo? _importedCharacter;
    [ObservableProperty] private string? _pobImportInput = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearImportedCharacterCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunBuildOptimizerCommand))]
    [NotifyCanExecuteChangedFor(nameof(DraftFromLockedChipsCommand))]
    [NotifyPropertyChangedFor(nameof(IsFrontierView))]
    [NotifyPropertyChangedFor(nameof(ShowQuickArchetypeStarters))]
    [NotifyPropertyChangedFor(nameof(ShowDiscoveredCorePills))]
    [NotifyPropertyChangedFor(nameof(ShowPreDraftCoreHint))]
    [NotifyPropertyChangedFor(nameof(ShowPlanChipTray))]
    [NotifyPropertyChangedFor(nameof(ShowOptimizerChipTray))]
    [NotifyPropertyChangedFor(nameof(UnifiedOptimizeButtonText))]
    [NotifyPropertyChangedFor(nameof(UnifiedModeBadgeText))]
    private bool _hasImportedCharacter;

    // Unified 1-Workspace Adaptive View Properties (Global Frontier <-> Guided Plan <-> Local Refinement)
    public bool IsFrontierView => !HasImportedCharacter;
    public bool ShowQuickArchetypeStarters => !HasImportedCharacter && !HasWorkbenchChips;
    public bool HasDiscoveredCores => DiscoveredArchetypes.Count > 0;
    public bool ShowDiscoveredCorePills => ShowQuickArchetypeStarters && HasDiscoveredCores;
    public bool ShowPreDraftCoreHint => ShowQuickArchetypeStarters && !HasDiscoveredCores;
    public bool ShowPlanChipTray => !HasImportedCharacter && HasWorkbenchChips;
    public bool ShowOptimizerChipTray => HasImportedCharacter;

    // Empty-filter overlay state for Builds DataGrid
    public bool HasActiveBuildFilters =>
        HasSkillFilter
        || !string.Equals(SelectedArchetype, "All", StringComparison.OrdinalIgnoreCase)
        || ParetoOnly
        || UseMaxBudget
        || OneButtonOnly
        || HasActiveConstraints;
    public bool ShowNoMatchingBuildsEmptyState => _allBuilds.Count > 0 && FilteredBuilds.Count == 0;
    public string UnifiedOptimizeButtonText =>
        HasImportedCharacter ? "Optimize Build"
        : HasWorkbenchChips ? "Draft Plan"
        : "Draft Builds";
    public string UnifiedModeBadgeText =>
        HasImportedCharacter ? $"Optimizing: {_importedCharacter?.SummaryBadge ?? "Imported Build"}"
        : HasWorkbenchChips ? $"Plan: {WorkbenchTitle}"
        : "Build Finder";

    // -------------------------------------------------------------------------
    // Build Optimizer Tab (Pre-Filled Lock/Unlock Toggle Chips + Perturbations)
    // -------------------------------------------------------------------------
    private PoBEvalResult? _optBaselineEval;
    private PoBEvalResult? _optLastAppliedEval;
    public PoBEvalResult? OptBaselineEval => _optBaselineEval;
    public double CurrentDivineRate => _currentEconomy?.DivineChaosRate ?? 150.0;
    public ObservableCollection<OptimizerToggleChip> OptimizerGearChips { get; } = new();
    public ObservableCollection<OptimizerToggleChip> OptimizerSupportChips { get; } = new();
    public ObservableCollection<OptimizerToggleChip> OptimizerTreeChips { get; } = new();
    public ObservableCollection<BuildPerturbation> OptimizerSuggestions { get; } = new();
    public ObservableCollection<BuildPerturbation> FilteredOptimizerSuggestions { get; } = new();
    public ObservableCollection<CharacterDiffItem> ActiveCharacterDiffs { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOptFilterAll))]
    [NotifyPropertyChangedFor(nameof(IsOptFilterPareto))]
    [NotifyPropertyChangedFor(nameof(IsOptFilterGear))]
    [NotifyPropertyChangedFor(nameof(IsOptFilterGems))]
    [NotifyPropertyChangedFor(nameof(IsOptFilterTree))]
    [NotifyPropertyChangedFor(nameof(IsOptFilterJoint))]
    private string _optFilterMode = "All";

    public bool IsOptFilterAll => OptFilterMode == "All";
    public bool IsOptFilterPareto => OptFilterMode == "Pareto";
    public bool IsOptFilterGear => OptFilterMode == "Gear";
    public bool IsOptFilterGems => OptFilterMode == "Gems";
    public bool IsOptFilterTree => OptFilterMode == "Tree";
    public bool IsOptFilterJoint => OptFilterMode == "Joint";

    [ObservableProperty] private BuildPerturbation? _selectedOptimizerSuggestion;
    partial void OnSelectedOptimizerSuggestionChanged(BuildPerturbation? value)
    {
        RefreshOptimizerPreviewAndDiff();
        OptimizerChartNeedsRefresh?.Invoke(false);
    }

    [ObservableProperty] private bool _optUseBudget;
    [ObservableProperty] private decimal? _optMaxBudgetChaos = 1500m;
    [ObservableProperty] private decimal? _optRegretBudget = 12m;
    [ObservableProperty] private bool _optProtectResistsAndEhp = true;

    // 5-Axis Directional Telemetry Strip (Before -> After)
    [ObservableProperty] private string _optBaselineDpsText = "—";
    [ObservableProperty] private string _optAfterDpsText = "—";
    [ObservableProperty] private string _optDeltaDpsText = "";
    [ObservableProperty] private string _optDpsDeltaTag = "Neutral";
    [ObservableProperty] private string _optDpsBreakdownTooltip = "Path of Building Full DPS breakdown";

    [ObservableProperty] private string _optBaselineEhpText = "—";
    [ObservableProperty] private string _optAfterEhpText = "—";
    [ObservableProperty] private string _optDeltaEhpText = "";
    [ObservableProperty] private string _optEhpDeltaTag = "Neutral";

    [ObservableProperty] private string _optAfterMaxHitText = "—";
    [ObservableProperty] private string _optBaseMaxHitText = "Phys / Ele";
    [ObservableProperty] private string _optDeltaMaxHitText = "";
    [ObservableProperty] private string _optMaxHitDeltaTag = "Neutral";

    [ObservableProperty] private string _optMinResText = "—";
    [ObservableProperty] private string _optMinResSubText = "Target 75%";
    [ObservableProperty] private string _optMinResTag = "Neutral";

    [ObservableProperty] private string _optManaText = "—";
    [ObservableProperty] private string _optManaSubText = "Live PoB check";
    [ObservableProperty] private string _optManaTag = "Neutral";

    // Live Character Diff Inspector Header & State
    [ObservableProperty] private string _optDiffModeBadge = "Baseline";
    [ObservableProperty] private string _optDiffModeTag = "Neutral";
    [ObservableProperty] private string _optDiffTitle = "Select an upgrade row to preview exact changes";
    [ObservableProperty] private string _optDiffCostSummary = "No changes selected";
    [ObservableProperty] private bool _hasActiveDiffs;
    [ObservableProperty] private string _optAppliedSummaryText = "Import a PoB build or click Refine in Build Finder, then unlock slots above to search upgrades.";

    // Stateful Bulk Lock/Unlock Toggle Button State (View B Optimizer)
    [ObservableProperty] private bool _isOptGearUnlocked;
    [ObservableProperty] private bool _isOptGemsUnlocked;
    [ObservableProperty] private bool _isOptTreeUnlocked;
    [ObservableProperty] private bool _hasAnyOptUnlocked;
    [ObservableProperty] private string _optGearToggleLabel = "Unlock Gear";
    [ObservableProperty] private string _optGemsToggleLabel = "Unlock Gems";
    [ObservableProperty] private string _optTreeToggleLabel = "Unlock Tree";
    [ObservableProperty] private string _optAllLockToggleLabel = "Unlock All";
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ResetAppliedOptimizationsCommand))]
    private bool _hasAppliedOptimizations;

    [ObservableProperty] private bool _importedKeepGearOnly = true;
    [ObservableProperty] private string _characterBadgeText = "Generic Lv90 Baseline";
    [ObservableProperty] private string _importedClassSummary = "No character imported — using generic Lv90 passive baseline";
    [ObservableProperty] private string _importedAurasSummary = "None (generic baseline)";
    public ObservableCollection<ImportedItemEntry> ImportedEquippedItems { get; } = new();

    public ObservableCollection<string> BossPresets { get; } = new(["None", "Standard Boss", "Guardian / Pinnacle", "Uber Pinnacle"]);
    [ObservableProperty] private string _selectedBossPreset = "Guardian / Pinnacle";
    [ObservableProperty] private bool _cfgPowerCharges;
    [ObservableProperty] private bool _cfgFrenzyCharges;
    [ObservableProperty] private bool _cfgEnduranceCharges;
    [ObservableProperty] private bool _cfgOnslaught;
    [ObservableProperty] private bool _cfgUnholyMight;
    [ObservableProperty] private bool _cfgTailwind;
    [ObservableProperty] private bool _cfgFullLife;
    [ObservableProperty] private bool _cfgLowLife;
    [ObservableProperty] private bool _cfgLeeching;
    [ObservableProperty] private bool _cfgConsecratedGround;
    [ObservableProperty] private bool _cfgEnemyChilled;
    [ObservableProperty] private bool _cfgEnemyFrozen;
    [ObservableProperty] private bool _cfgEnemyShocked;
    [ObservableProperty] private decimal? _cfgShockEffectPct = 15m;
    [ObservableProperty] private bool _cfgEnemyIgnited;
    [ObservableProperty] private bool _cfgEnemyBleeding;
    [ObservableProperty] private bool _cfgEnemyPoisoned;
    [ObservableProperty] private bool _cfgEnemyIntimidated;
    [ObservableProperty] private bool _cfgEnemyUnnerved;
    [ObservableProperty] private bool _cfgEnemyCoveredInAsh;
    [ObservableProperty] private bool _cfgEnemyMaimed;
    [ObservableProperty] private decimal? _cfgWitheredStacks = 0m;
    [ObservableProperty] private string? _cfgCustomMods = "";

    public ObservableCollection<EvaluatedBuild> FilteredBuilds { get; } = new();
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendSelectedBuildToOptimizerCommand))]
    private EvaluatedBuild? _selectedBuild;
    public ObservableCollection<SlotChoice> SelectedBuildSlots { get; } = new();

    public MainViewModel(string? customDbPath = null, UiPreferences? prefs = null)
    {
        _economyRepo = new EconomyRepository(customDbPath ?? EconomyRepository.DefaultDbPath);
        _evalCache = new EvalCacheRepository(customDbPath is null
            ? EvalCacheRepository.DefaultDbPath
            : customDbPath + ".evalcache.db");
        _ninjaClient = new PoeNinjaClient();
        _uiPrefs = prefs ?? UiPreferences.Load();

        _isDarkTheme = !string.Equals(_uiPrefs.ThemeMode, "Light", StringComparison.OrdinalIgnoreCase);
        _themeToggleLabel = _isDarkTheme ? "Light Mode" : "Dark Mode";
        var savedProf = ParsePerformanceProfile(_uiPrefs.PerformanceProfile);
        _selectedPerformanceProfile = FormatPerformanceProfile(savedProf);
        int plannedWorkers = DynamicCpuScheduler.ComputeOptimalWorkerCount(profile: savedProf);
        _hardwareSummaryText = new DynamicCpuScheduler(plannedWorkers, profile: savedProf).HardwareSummary;

        // Auto-clear stale PoB eval & residual cache on version upgrades (preserving poe.ninja economy snapshots!)
        string appVer = typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.36.0";
        AppVersionDisplay = $"v{appVer}";
        _updateStatusText = $"Current version: v{appVer}";
        bool autoCleared = _evalCache.EnsureCacheMatchesAppVersion(appVer);

        // Immediately hydrate cached poe.ninja prices & last optimization builds from local SQLite
        // so the chart, table, and prices appear on frame 1 (before PoB workers finish booting!)
        LoadCachedStateImmediately();

        if (autoCleared)
            StatusMessage = $"Updated to PoE Drafter v{appVer}. Refreshed local cache.";
    }

    private void BeginActivity(string message, bool indeterminate = false, double initialPercent = 0)
    {
        IsBusy = true;
        ShowProgressBar = true;
        IsProgressIndeterminate = indeterminate;
        ProgressPercent = Math.Clamp(initialPercent, 0, 100);
        StatusMessage = message;
        ActivityElapsedText = "0.0s";

        _elapsedTimerCts?.Cancel();
        _elapsedTimerCts?.Dispose();
        var timerCts = new CancellationTokenSource();
        _elapsedTimerCts = timerCts;
        _activityStopwatch = System.Diagnostics.Stopwatch.StartNew();

        if (Avalonia.Application.Current is not null)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    while (!timerCts.IsCancellationRequested)
                    {
                        await Task.Delay(250, timerCts.Token);
                        var sw = _activityStopwatch;
                        if (sw is null || timerCts.IsCancellationRequested) break;
                        string elapsed = $"{sw.Elapsed.TotalSeconds:0.0}s";
                        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                        {
                            if (!timerCts.IsCancellationRequested)
                                ActivityElapsedText = elapsed;
                        });
                    }
                }
                catch (OperationCanceledException) { }
            });
        }
    }

    private void AdvanceProgress(double percent, string? message = null, bool indeterminate = false)
    {
        IsProgressIndeterminate = indeterminate;
        if (!indeterminate)
        {
            double clamped = Math.Clamp(percent, 0, 100);
            if (clamped > ProgressPercent)
                ProgressPercent = clamped;
        }
        if (!string.IsNullOrWhiteSpace(message))
            StatusMessage = message;
    }

    private void EndActivity()
    {
        _elapsedTimerCts?.Cancel();
        _elapsedTimerCts?.Dispose();
        _elapsedTimerCts = null;
        _activityStopwatch?.Stop();
        _activityStopwatch = null;
        IsProgressIndeterminate = false;
        ShowProgressBar = false;
        ActivityElapsedText = "";
        IsBusy = false;
    }

    public void LoadCachedStateImmediately()
    {
        RefreshSnapshotHistory();
        var latest = _economyRepo.LoadLatestSnapshot();
        if (latest is not null)
        {
            ApplyLoadedEconomy(latest);
            SelectedLeague = latest.League;
            if (!AvailableLeagues.Contains(latest.League))
                AvailableLeagues.Insert(0, latest.League);
        }

        var lastRun = _evalCache.LoadLastBuilds();
        if (lastRun is { } saved && saved.Builds.Count > 0)
        {
            _finderBuilds = saved.Builds;
            _allBuilds = _finderBuilds;
            SlotOptimizerEngine.MarkParetoFrontier(_allBuilds);
            RebuildSkillFilterSuggestions();
            ApplyBuildFilters();
        }
        RefreshArchetypeDiscovery();
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        IsDarkTheme = !IsDarkTheme;
        ThemeToggleLabel = IsDarkTheme ? "Light Mode" : "Dark Mode";
        string mode = IsDarkTheme ? "Dark" : "Light";
        _uiPrefs.ThemeMode = mode;
        _uiPrefs.Save();

        App.ApplyThemeVariant(mode);
        ThemeChanged?.Invoke(IsDarkTheme);
    }

    public IReadOnlyList<EvaluatedBuild> CurrentDisplayedBuilds => FilteredBuilds;

    private bool CanRunAction() => IsEngineReady && !IsBusy;
    private bool CanCancel() => IsBusy;
    private bool CanLoadSnapshot() => SelectedSnapshotSummary is not null && !IsBusy;
    private bool CanClearImported() => IsEngineReady && !IsBusy && HasImportedCharacter;

    partial void OnImportedKeepGearOnlyChanged(bool value) => UpdateCharacterBadge();

    private void UpdateCharacterBadge()
    {
        if (_importedCharacter is null)
        {
            CharacterBadgeText = "Generic Lv90 Baseline";
            return;
        }
        string mode = ImportedKeepGearOnly ? "Keep Gear" : "Upgrade Gear";
        CharacterBadgeText = $"{_importedCharacter.SummaryBadge} • {mode}";
    }

    [RelayCommand(CanExecute = nameof(CanRunAction))]
    private async Task ImportPoBCharacterAsync()
    {
        if (_pobPool is null) return;
        string raw = (PobImportInput ?? "").Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            StatusMessage = "Paste a Path of Building export code or pobb.in link first.";
            return;
        }

        bool isUrl = raw.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        BeginActivity(isUrl ? "Fetching build from pobb.in..." : "Decoding Path of Building code...", indeterminate: isUrl, initialPercent: 12);
        _activeCts = new CancellationTokenSource();
        try
        {
            string xml = await PoBWorkerPool.DecodePoBInputAsync(raw, _activeCts.Token);
            AdvanceProgress(48, "Loading character gear, skills, and passive tree...");

            var info = await _pobPool.SetImportedBuildOnAllWorkersAsync(xml, _activeCts.Token);
            _importedCharacter = info;
            HasImportedCharacter = true;
            UpdateCharacterBadge();

            ImportedClassSummary = $"Lv{info.Level} {info.AscendancyOrClass} ({info.ClassName}) · {info.AllocatedNodes} passives · Weapon: {info.WeaponBaseCategory}"
                + (string.IsNullOrWhiteSpace(info.MainSkillName) ? "" : $" · Skill: {info.MainSkillName}");
            ImportedAurasSummary = info.ActiveAuras.Count > 0
                ? string.Join(", ", info.ActiveAuras.Distinct(StringComparer.OrdinalIgnoreCase))
                : "None detected";

            ImportedEquippedItems.Clear();
            foreach (var item in info.EquippedItems)
                ImportedEquippedItems.Add(item);

            ApplyPoBConfigToViewModel(info.Config);
            AdvanceProgress(78, "Evaluating baseline character stats...");
            await PopulateOptimizerForLoadedCharacterAsync(info, _activeCts.Token);
            SelectedTabIndex = 0;
            OnPropertyChanged(nameof(UnifiedModeBadgeText));
            AdvanceProgress(100, $"Imported {info.SummaryBadge}. Unlock slots above, then click Optimize Build.");
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Import cancelled.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Import failed: {ex.Message}";
        }
        finally
        {
            EndActivity();
            _activeCts?.Dispose();
            _activeCts = null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanClearImported))]
    private async Task ClearImportedCharacterAsync()
    {
        if (_pobPool is null) return;
        BeginActivity("Switching back to Build Finder...", indeterminate: true);
        try
        {
            await ClearImportedCharacterCoreAsync();
            StatusMessage = "Returned to Build Finder.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Clear character failed: {ex.Message}";
        }
        finally
        {
            EndActivity();
        }
    }

    private async Task ClearImportedCharacterCoreAsync()
    {
        if (_pobPool is null) return;
        await _pobPool.ClearImportedBuildOnAllWorkersAsync();
        _importedCharacter = null;
        _optBaselineEval = null;
        _optLastAppliedEval = null;
        HasImportedCharacter = false;
        ImportedEquippedItems.Clear();
        OptimizerGearChips.Clear();
        OptimizerSupportChips.Clear();
        OptimizerTreeChips.Clear();
        OptimizerSuggestions.Clear();
        FilteredOptimizerSuggestions.Clear();
        ActiveCharacterDiffs.Clear();
        HasActiveDiffs = false;
        HasAppliedOptimizations = false;
        OptFilterMode = "All";
        ResetOptimizerTelemetryStrings();
        OptAppliedSummaryText = "Import a PoB build or click Refine on any build to unlock slots and find upgrades.";
        ImportedClassSummary = "No character imported";
        ImportedAurasSummary = "None";
        RefreshOptLockToggleStates();
        UpdateCharacterBadge();
    }

    // -------------------------------------------------------------------------
    // Build Optimizer Tab Commands & Helpers
    // -------------------------------------------------------------------------
    private bool CanSendSelectedToOptimizer() => IsEngineReady && !IsBusy && SelectedBuild is not null;
    private bool CanRunBuildOptimizer() => IsEngineReady && !IsBusy && HasImportedCharacter && _importedCharacter is not null;
    private bool CanResetAppliedOptimizations() => HasAppliedOptimizations;

    [RelayCommand(CanExecute = nameof(CanSendSelectedToOptimizer))]
    private async Task SendSelectedBuildToOptimizerAsync()
    {
        if (SelectedBuild is null || _pobPool is null) return;
        BeginActivity($"Opening {SelectedBuild.SkillName} for upgrade search...", initialPercent: 18);
        _activeCts = new CancellationTokenSource();
        try
        {
            string? code = await GeneratePoBExportCodeAsync(SelectedBuild);
            if (string.IsNullOrWhiteSpace(code))
            {
                StatusMessage = "Could not export build into upgrade view.";
                return;
            }
            string xml = PoBWorkerPool.DecodePoBImportCode(code);
            AdvanceProgress(52, $"Loading {SelectedBuild.SkillName} gear, skills, and tree...");
            var info = await _pobPool.SetImportedBuildOnAllWorkersAsync(xml, _activeCts.Token);
            _importedCharacter = info;
            HasImportedCharacter = true;
            UpdateCharacterBadge();

            ImportedClassSummary = $"Lv{info.Level} {info.AscendancyOrClass} ({info.ClassName}) · {info.AllocatedNodes} passives · Weapon: {info.WeaponBaseCategory}"
                + (string.IsNullOrWhiteSpace(info.MainSkillName) ? "" : $" · Skill: {info.MainSkillName}");
            ImportedAurasSummary = info.ActiveAuras.Count > 0
                ? string.Join(", ", info.ActiveAuras.Distinct(StringComparer.OrdinalIgnoreCase))
                : "None detected";
            ImportedEquippedItems.Clear();
            foreach (var item in info.EquippedItems)
                ImportedEquippedItems.Add(item);

            ApplyPoBConfigToViewModel(info.Config);
            AdvanceProgress(78, "Evaluating baseline character stats...");
            await PopulateOptimizerForLoadedCharacterAsync(info, _activeCts.Token);
            SelectedTabIndex = 0;
            AdvanceProgress(100, $"Loaded {SelectedBuild.SkillDisplayName}. Unlock slots above, then click Optimize Build.");
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Cancelled.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not open build: {ex.Message}";
        }
        finally
        {
            EndActivity();
            _activeCts?.Dispose();
            _activeCts = null;
        }
    }

    private async Task PopulateOptimizerForLoadedCharacterAsync(ImportedCharacterInfo info, CancellationToken ct)
    {
        var allChips = BuildOptimizerEngine.BuildToggleChipsForCharacter(info);
        OptimizerGearChips.Clear();
        OptimizerSupportChips.Clear();
        OptimizerTreeChips.Clear();
        OptimizerSuggestions.Clear();
        FilteredOptimizerSuggestions.Clear();
        ActiveCharacterDiffs.Clear();
        _optLastAppliedEval = null;
        HasActiveDiffs = false;
        HasAppliedOptimizations = false;
        OptFilterMode = "All";

        foreach (var ch in allChips)
        {
            switch (ch.Category)
            {
                case OptimizerChipCategory.Gear:
                    OptimizerGearChips.Add(ch);
                    break;
                case OptimizerChipCategory.ActiveSkill:
                case OptimizerChipCategory.Support:
                    OptimizerSupportChips.Add(ch);
                    break;
                default:
                    OptimizerTreeChips.Add(ch);
                    break;
            }
        }

        // Default: unlock Anoint + Utility + Tree + non-unique gear slots gently? No: keep ALL locked initially
        // except Anoint & Utility so user sees exact current pieces clearly, OR let user click chips / quick buttons!
        if (_buildOptimizer is not null && !string.IsNullOrWhiteSpace(info.MainSkillName))
        {
            _optBaselineEval = await _buildOptimizer.EvaluateCurrentCharacterAsync(info, BuildPoBConfigState(), ct);
            UpdateOptimizerKpiStrip(_optBaselineEval, _optBaselineEval, []);
        }
        OptimizerChartNeedsRefresh?.Invoke(true);
        RefreshOptLockToggleStates();
        OptAppliedSummaryText = "Unlock any slots above, then click Optimize Build to find upgrades.";
    }

    public void ToggleOptimizerChip(OptimizerToggleChip chip)
    {
        chip.IsLocked = !chip.IsLocked;
        RefreshOptLockToggleStates();
        int unlockedCount = GetAllOptimizerChips().Count(c => c.IsUnlocked);
        OptAppliedSummaryText = unlockedCount == 0
            ? "All slots locked. Click any chip above to unlock it for upgrades."
            : $"{unlockedCount} slot{(unlockedCount == 1 ? "" : "s")} unlocked. Click Optimize Build to search upgrades.";
    }

    private IEnumerable<OptimizerToggleChip> GetAllOptimizerChips() =>
        OptimizerGearChips.Concat(OptimizerSupportChips).Concat(OptimizerTreeChips);

    private void RefreshOptLockToggleStates()
    {
        int gearTotal = OptimizerGearChips.Count;
        int gearUnlocked = OptimizerGearChips.Count(c => c.IsUnlocked);
        IsOptGearUnlocked = gearUnlocked > 0;
        OptGearToggleLabel = gearUnlocked == 0
            ? "Unlock Gear"
            : (gearUnlocked >= gearTotal ? "Lock Gear" : $"Lock Gear ({gearUnlocked}/{gearTotal})");

        int gemsTotal = OptimizerSupportChips.Count;
        int gemsUnlocked = OptimizerSupportChips.Count(c => c.IsUnlocked);
        IsOptGemsUnlocked = gemsUnlocked > 0;
        OptGemsToggleLabel = gemsUnlocked == 0
            ? "Unlock Gems"
            : (gemsUnlocked >= gemsTotal ? "Lock Gems" : $"Lock Gems ({gemsUnlocked}/{gemsTotal})");

        var treeUnlockable = OptimizerTreeChips.Where(c => c.Category != OptimizerChipCategory.Keystone).ToList();
        int treeRefTotal = treeUnlockable.Count > 0 ? treeUnlockable.Count : OptimizerTreeChips.Count;
        int treeUnlocked = OptimizerTreeChips.Count(c => c.IsUnlocked);
        IsOptTreeUnlocked = treeUnlocked > 0;
        OptTreeToggleLabel = treeUnlocked == 0
            ? "Unlock Tree"
            : (treeUnlocked >= treeRefTotal ? "Lock Tree" : $"Lock Tree ({treeUnlocked}/{treeRefTotal})");

        HasAnyOptUnlocked = gearUnlocked > 0 || gemsUnlocked > 0 || treeUnlocked > 0;
        OptAllLockToggleLabel = HasAnyOptUnlocked ? "Lock All" : "Unlock All";
    }

    [RelayCommand]
    private void ToggleOptGearLock()
    {
        if (IsOptGearUnlocked)
        {
            foreach (var c in OptimizerGearChips) c.IsLocked = true;
            RefreshOptLockToggleStates();
            int rem = GetAllOptimizerChips().Count(c => c.IsUnlocked);
            OptAppliedSummaryText = rem == 0
                ? "All slots locked. Click any chip above to unlock it for upgrades."
                : $"Gear locked. {rem} other slot{(rem == 1 ? "" : "s")} still unlocked.";
        }
        else
        {
            UnlockAllOptGear();
        }
    }

    [RelayCommand]
    private void ToggleOptGemsLock()
    {
        if (IsOptGemsUnlocked)
        {
            foreach (var c in OptimizerSupportChips) c.IsLocked = true;
            RefreshOptLockToggleStates();
            int rem = GetAllOptimizerChips().Count(c => c.IsUnlocked);
            OptAppliedSummaryText = rem == 0
                ? "All slots locked. Click any chip above to unlock it for upgrades."
                : $"Gems locked. {rem} other slot{(rem == 1 ? "" : "s")} still unlocked.";
        }
        else
        {
            UnlockAllOptSupports();
        }
    }

    [RelayCommand]
    private void ToggleOptTreeLock()
    {
        if (IsOptTreeUnlocked)
        {
            foreach (var c in OptimizerTreeChips) c.IsLocked = true;
            RefreshOptLockToggleStates();
            int rem = GetAllOptimizerChips().Count(c => c.IsUnlocked);
            OptAppliedSummaryText = rem == 0
                ? "All slots locked. Click any chip above to unlock it for upgrades."
                : $"Tree and utility locked. {rem} other slot{(rem == 1 ? "" : "s")} still unlocked.";
        }
        else
        {
            UnlockAllOptTree();
        }
    }

    [RelayCommand]
    private void ToggleOptAllLock()
    {
        if (HasAnyOptUnlocked)
        {
            LockAllOptChips();
        }
        else
        {
            foreach (var c in OptimizerGearChips) c.IsLocked = false;
            foreach (var c in OptimizerSupportChips) c.IsLocked = false;
            foreach (var c in OptimizerTreeChips.Where(c => c.Category != OptimizerChipCategory.Keystone))
                c.IsLocked = false;
            RefreshOptLockToggleStates();
            int total = GetAllOptimizerChips().Count(c => c.IsUnlocked);
            OptAppliedSummaryText = $"{total} slots unlocked across gear, gems, and tree. Click Optimize Build to search upgrades.";
        }
    }

    [RelayCommand]
    private void UnlockAllOptGear()
    {
        foreach (var c in OptimizerGearChips) c.IsLocked = false;
        RefreshOptLockToggleStates();
        OptAppliedSummaryText = $"{GetAllOptimizerChips().Count(c => c.IsUnlocked)} slots unlocked for gear upgrades.";
    }

    [RelayCommand]
    private void UnlockAllOptSupports()
    {
        foreach (var c in OptimizerSupportChips) c.IsLocked = false;
        RefreshOptLockToggleStates();
        OptAppliedSummaryText = $"{GetAllOptimizerChips().Count(c => c.IsUnlocked)} slots unlocked for active skill and support gem upgrades.";
    }

    [RelayCommand]
    private void UnlockAllOptTree()
    {
        foreach (var c in OptimizerTreeChips.Where(c => c.Category != OptimizerChipCategory.Keystone))
            c.IsLocked = false;
        RefreshOptLockToggleStates();
        OptAppliedSummaryText = $"{GetAllOptimizerChips().Count(c => c.IsUnlocked)} slots unlocked for passive tree, anoint, and utility upgrades.";
    }

    [RelayCommand]
    private void LockAllOptChips()
    {
        foreach (var c in GetAllOptimizerChips()) c.IsLocked = true;
        RefreshOptLockToggleStates();
        OptAppliedSummaryText = "All slots locked. Click any chip above to unlock it for upgrades.";
    }

    [RelayCommand(CanExecute = nameof(CanRunAction))]
    private async Task UnifiedOptimizeAsync()
    {
        if (HasImportedCharacter && _importedCharacter is not null)
        {
            await RunBuildOptimizerAsync();
        }
        else if (HasWorkbenchChips)
        {
            await DraftFromWorkbenchAsync();
        }
        else
        {
            _activeArchetypeSeed = null;
            ActiveArchetypeBannerTitle = "";
            ActiveArchetypeChips.Clear();
            OnPropertyChanged(nameof(HasActiveArchetypeSeed));
            await RunOptimizationAsync();
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunBuildOptimizer))]
    private async Task DraftFromLockedChipsAsync()
    {
        if (_importedCharacter is null || _catalog is null || _pobPool is null) return;
        var character = _importedCharacter;

        // Collect all LOCKED pieces that define a transferable build plan on the Frontier:
        // Locked Unique gear items, Ascendancy, and Locked Keystones (fallback to Main Skill if none)
        var lockedPlanChips = new List<ArchetypeChip>();

        var lockedGearKeys = new HashSet<string>(
            OptimizerGearChips.Where(c => c.IsLocked).Select(c => c.Key),
            StringComparer.OrdinalIgnoreCase);

        foreach (var item in character.EquippedItems)
        {
            if (lockedGearKeys.Contains(item.Slot)
                && item.Rarity.Equals("UNIQUE", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(item.Name))
            {
                var u = _catalog.Uniques.FirstOrDefault(x => x.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase));
                if (u is not null)
                {
                    string slotName = u.Slot.ToPoBSlotName();
                    lockedPlanChips.Add(new ArchetypeChip(
                        Kind: ArchetypeChipKind.Unique,
                        Key: u.Name,
                        DisplayLabel: u.Name,
                        SlotOrGroup: slotName,
                        Detail: $"Locked Unique ({slotName})",
                        ChaosPrice: u.ChaosPrice,
                        IsTwoHanded: u.IsTwoHanded,
                        IsBow: u.ItemClass.Contains("Bow", StringComparison.OrdinalIgnoreCase),
                        IsQuiver: u.ItemClass.Contains("Quiver", StringComparison.OrdinalIgnoreCase)));
                }
            }
        }

        foreach (var ks in OptimizerTreeChips.Where(c => c.Category == OptimizerChipCategory.Keystone && c.IsLocked))
        {
            lockedPlanChips.Add(new ArchetypeChip(
                Kind: ArchetypeChipKind.Keystone,
                Key: ks.Key,
                DisplayLabel: ks.Key,
                SlotOrGroup: "Keystone",
                Detail: $"Locked Keystone: {ks.Key}"));
        }

        if (!string.IsNullOrWhiteSpace(character.AscendancyName)
            && !character.AscendancyName.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            lockedPlanChips.Add(new ArchetypeChip(
                Kind: ArchetypeChipKind.Ascendancy,
                Key: character.AscendancyName,
                DisplayLabel: character.AscendancyName,
                SlotOrGroup: "Ascendancy",
                Detail: $"Character Ascendancy: {character.AscendancyName}"));
        }

        if (lockedPlanChips.Count == 0 && !string.IsNullOrWhiteSpace(character.MainSkillName))
        {
            lockedPlanChips.Add(new ArchetypeChip(
                Kind: ArchetypeChipKind.Skill,
                Key: character.MainSkillName,
                DisplayLabel: character.MainSkillName,
                SlotOrGroup: "Skill",
                Detail: $"Main Skill: {character.MainSkillName}"));
        }

        string planTitle = string.IsNullOrWhiteSpace(character.AscendancyOrClass)
            ? "Draft From Locked Core"
            : $"Locked {character.AscendancyOrClass} Core";

        // Single unified busy/progress pipeline: switch out of imported mode -> draft around locked core (zero double progress bar!)
        BeginActivity($"Drafting builds around {planTitle}...", initialPercent: 4);
        _activeCts = new CancellationTokenSource();
        try
        {
            await ClearImportedCharacterCoreAsync();
            AdvanceProgress(8, $"Preparing build plan ({planTitle})...");
            _workbenchSeed.Name = planTitle;
            _workbenchSeed.Chips = lockedPlanChips;
            WorkbenchTitle = planTitle;
            WorkbenchReplacementNote = "";
            HasWorkbenchReplacementNote = false;
            SyncWorkbenchCollections();
            ApplyWorkbenchAsActiveArchetype();
            SelectedTabIndex = 0;
            await RunOptimizationCoreAsync(progressMin: 8, progressMax: 100, _activeCts.Token);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Draft cancelled.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Draft failed: {ex.Message}";
        }
        finally
        {
            EndActivity();
            _activeCts?.Dispose();
            _activeCts = null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunBuildOptimizer))]
    private async Task RunBuildOptimizerAsync()
    {
        if (_buildOptimizer is null || _catalog is null || _importedCharacter is null) return;
        var allChips = GetAllOptimizerChips().ToList();
        if (!allChips.Any(c => c.IsUnlocked))
        {
            // Helpful default: if user clicks Optimize Build with everything locked,
            // automatically unlock Supports + Anoint + Tree + Utility (keeping Main Skill locked unless unlocked via Unlock Gems).
            foreach (var c in OptimizerSupportChips.Where(c => c.Category == OptimizerChipCategory.Support)) c.IsLocked = false;
            foreach (var c in OptimizerTreeChips.Where(c => c.Category != OptimizerChipCategory.Keystone)) c.IsLocked = false;
            RefreshOptLockToggleStates();
        }

        BeginActivity("Searching upgrades across unlocked slots...", initialPercent: 4);
        OptAppliedSummaryText = "Searching upgrades across unlocked slots...";
        _activeCts = new CancellationTokenSource();
        try
        {
            var opts = new BuildOptimizerOptions
            {
                UseMaxBudget = OptUseBudget,
                MaxBudgetChaos = Math.Max(10.0, (double)(OptMaxBudgetChaos ?? 1500m)),
                RegretBudget = Math.Clamp((int)(OptRegretBudget ?? 12m), 0, 60),
                ProtectResistsAndEhp = OptProtectResistsAndEhp,
                ExcludeAwakenedGems = ExcludeAwakenedGems,
                HideScarceItems = HideScarceItems,
                PoBConfig = BuildPoBConfigState()
            };

            var prog = new Progress<string>(msg =>
            {
                if (msg.StartsWith('[') && msg.IndexOf("%]", StringComparison.Ordinal) is int endIdx && endIdx > 1)
                {
                    if (int.TryParse(msg.AsSpan(1, endIdx - 1), out int pct))
                        AdvanceProgress(Math.Clamp(pct, 5, 98), msg[(endIdx + 2)..].TrimStart());
                    else
                        StatusMessage = msg[(endIdx + 2)..].TrimStart();
                }
                else
                {
                    StatusMessage = msg;
                }
                OptAppliedSummaryText = StatusMessage;
            });
            var run = await _buildOptimizer.FindUpgradesAsync(_importedCharacter, _catalog, _currentEconomy, allChips, opts, prog, _activeCts.Token);

            _optBaselineEval = run.BaselineEval;
            _optLastAppliedEval = null;
            OptimizerSuggestions.Clear();
            foreach (var s in run.Suggestions)
                OptimizerSuggestions.Add(s);
            OptFilterMode = "All";
            RefreshFilteredOptimizerSuggestions();
            SelectedOptimizerSuggestion = FilteredOptimizerSuggestions.FirstOrDefault();
            HasAppliedOptimizations = false;

            RefreshOptimizerPreviewAndDiff();
            OptimizerChartNeedsRefresh?.Invoke(true);
            AdvanceProgress(100);

            if (!string.IsNullOrWhiteSpace(run.DiagnosticNote))
            {
                OptAppliedSummaryText = run.DiagnosticNote;
            }
            else if (run.Suggestions.Count > 0)
            {
                int bestValCount = run.Suggestions.Count(s => s.IsParetoOptimal);
                int rebalanceCount = run.Suggestions.Count(s => s.NeedsRebalance);
                string rbNote = rebalanceCount > 0 ? $" · {rebalanceCount} need resist/eHP rebalance" : "";
                OptAppliedSummaryText = $"Found {run.Suggestions.Count} upgrades ({bestValCount} best value{rbNote}) in {run.ElapsedSeconds:F1}s. Select any row to preview diff.";
            }
            else
            {
                string extra = run.FilteredByProtectCount > 0
                    ? $" ({run.FilteredByProtectCount} hidden by Protect Res & eHP.)"
                    : " Unlock more slots or click Draft New Builds to explore broader changes.";
                OptAppliedSummaryText = $"Checked {run.EvaluatedCandidates} options in {run.ElapsedSeconds:F1}s. No stronger upgrades found.{extra}";
            }
            StatusMessage = OptAppliedSummaryText;
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Upgrade search cancelled.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Upgrade search failed: {ex.Message}";
            OptAppliedSummaryText = StatusMessage;
        }
        finally
        {
            EndActivity();
            _activeCts?.Dispose();
            _activeCts = null;
        }
    }

    [RelayCommand]
    private void SetOptFilterMode(string? mode)
    {
        string normalized = string.IsNullOrWhiteSpace(mode) ? "All" : mode.Trim();
        OptFilterMode = normalized;
        RefreshFilteredOptimizerSuggestions();
    }

    private void RefreshFilteredOptimizerSuggestions()
    {
        var prevSel = SelectedOptimizerSuggestion;
        FilteredOptimizerSuggestions.Clear();
        foreach (var s in OptimizerSuggestions)
        {
            bool match = OptFilterMode switch
            {
                "Pareto" => s.IsParetoOptimal,
                "Gear" => s.FilterCategory == "Gear",
                "Gems" => s.FilterCategory == "Gems",
                "Tree" => s.FilterCategory == "Tree",
                "Joint" => s.FilterCategory == "Joint",
                _ => true
            };
            if (match) FilteredOptimizerSuggestions.Add(s);
        }

        if (prevSel is not null && FilteredOptimizerSuggestions.Contains(prevSel))
            SelectedOptimizerSuggestion = prevSel;
        else
            SelectedOptimizerSuggestion = FilteredOptimizerSuggestions.FirstOrDefault();
    }

    public async Task ToggleApplyPerturbationAsync(BuildPerturbation target)
    {
        if (_buildOptimizer is null || _importedCharacter is null || _optBaselineEval is null) return;

        bool nextState = !target.IsApplied;
        if (nextState && !string.IsNullOrWhiteSpace(target.ConflictGroup))
        {
            // Mutually exclude conflicting perturbations (including EM Joint Packages, Joint Re-Links, and overlapping gear slots!)
            bool targetIsPkg = target.ConflictGroup.Equals("Package:Joint", StringComparison.OrdinalIgnoreCase);
            bool targetIsJointSup = target.ConflictGroup.Equals("Supports:Joint", StringComparison.OrdinalIgnoreCase)
                || (target.Kind == PerturbationKind.ActiveSkillSwap && target.NewSupportNames is { Count: > 0 });
            bool targetIsSingleSup = target.ConflictGroup.StartsWith("Support:", StringComparison.OrdinalIgnoreCase);
            foreach (var other in OptimizerSuggestions)
            {
                if (other == target || !other.IsApplied) continue;
                bool otherIsPkg = other.ConflictGroup.Equals("Package:Joint", StringComparison.OrdinalIgnoreCase);
                bool otherIsJointSup = other.ConflictGroup.Equals("Supports:Joint", StringComparison.OrdinalIgnoreCase)
                    || (other.Kind == PerturbationKind.ActiveSkillSwap && other.NewSupportNames is { Count: > 0 });
                bool sameGroup = other.ConflictGroup.Equals(target.ConflictGroup, StringComparison.OrdinalIgnoreCase);
                bool activeSkillConflict = !string.IsNullOrWhiteSpace(target.NewActiveSkillName)
                    && !string.IsNullOrWhiteSpace(other.NewActiveSkillName);
                bool supConflict = (targetIsJointSup && (other.ConflictGroup.StartsWith("Support:", StringComparison.OrdinalIgnoreCase) || otherIsJointSup))
                    || (targetIsSingleSup && otherIsJointSup);
                bool gearSlotConflict = target.OverrideUniqueNameBySlot is { Count: > 0 }
                    && other.OverrideUniqueNameBySlot is { Count: > 0 }
                    && target.OverrideUniqueNameBySlot.Keys.Any(k => other.OverrideUniqueNameBySlot.ContainsKey(k));
                if (sameGroup || activeSkillConflict || supConflict || gearSlotConflict || targetIsPkg || otherIsPkg)
                    other.IsApplied = false;
            }
        }
        target.IsApplied = nextState;

        var applied = OptimizerSuggestions.Where(s => s.IsApplied).ToList();
        HasAppliedOptimizations = applied.Count > 0;

        if (applied.Count == 0)
        {
            _optLastAppliedEval = null;
            RefreshOptimizerPreviewAndDiff();
            return;
        }

        try
        {
            var stackEval = await _buildOptimizer.EvaluateAppliedStackAsync(_importedCharacter, applied, BuildPoBConfigState(), includeExportCode: false);
            _optLastAppliedEval = stackEval;
            RefreshOptimizerPreviewAndDiff();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Preview failed: {ex.Message}";
        }
    }

    [RelayCommand(CanExecute = nameof(CanResetAppliedOptimizations))]
    private void ResetAppliedOptimizations()
    {
        foreach (var s in OptimizerSuggestions) s.IsApplied = false;
        _optLastAppliedEval = null;
        HasAppliedOptimizations = false;
        RefreshOptimizerPreviewAndDiff();
    }

    private List<BuildPerturbation> GetActiveDiffPerturbations(out bool isPreviewMode)
    {
        var applied = OptimizerSuggestions.Where(s => s.IsApplied).ToList();
        if (applied.Count > 0)
        {
            isPreviewMode = false;
            return applied;
        }
        if (SelectedOptimizerSuggestion is { } sel)
        {
            isPreviewMode = true;
            return [sel];
        }
        isPreviewMode = false;
        return [];
    }

    public async Task<string?> GenerateOptimizedPoBCodeAsync()
    {
        if (_buildOptimizer is null || _importedCharacter is null) return null;
        var active = GetActiveDiffPerturbations(out _);
        var ev = await _buildOptimizer.EvaluateAppliedStackAsync(_importedCharacter, active, BuildPoBConfigState(), includeExportCode: true);
        return ev.PoBExportCode;
    }

    /// <summary>
    /// Builds a clean plain-text trade shopping list &amp; passive tree respec checklist
    /// for the currently applied stack (or currently previewed row if none are applied).
    /// </summary>
    public string? BuildActiveShoppingChecklistText()
    {
        if (_importedCharacter is null || _optBaselineEval is null) return null;
        var active = GetActiveDiffPerturbations(out bool isPreview);
        if (active.Count == 0 || ActiveCharacterDiffs.Count == 0) return null;

        var afterEv = !isPreview && _optLastAppliedEval is not null
            ? _optLastAppliedEval
            : (active[0].PreviewEval ?? _optBaselineEval);

        return BuildOptimizerEngine.BuildShoppingAndRespecChecklist(
            _importedCharacter,
            _optBaselineEval,
            afterEv,
            active,
            ActiveCharacterDiffs,
            CurrentDivineRate);
    }

    /// <summary>
    /// Test helper allowing unit tests to exercise View B live ghost preview, filtering, and diff generation
    /// deterministically without booting a PoB worker pool.
    /// </summary>
    public void LoadOptimizerPreviewForTest(
        ImportedCharacterInfo character,
        PoBEvalResult baseline,
        IEnumerable<BuildPerturbation> suggestions)
    {
        _importedCharacter = character;
        _optBaselineEval = baseline;
        _optLastAppliedEval = null;
        HasImportedCharacter = true;

        OptimizerGearChips.Clear();
        OptimizerSupportChips.Clear();
        OptimizerTreeChips.Clear();
        foreach (var ch in BuildOptimizerEngine.BuildToggleChipsForCharacter(character))
        {
            switch (ch.Category)
            {
                case OptimizerChipCategory.Gear:
                    OptimizerGearChips.Add(ch);
                    break;
                case OptimizerChipCategory.ActiveSkill:
                case OptimizerChipCategory.Support:
                    OptimizerSupportChips.Add(ch);
                    break;
                default:
                    OptimizerTreeChips.Add(ch);
                    break;
            }
        }
        RefreshOptLockToggleStates();

        OptimizerSuggestions.Clear();
        foreach (var s in suggestions) OptimizerSuggestions.Add(s);
        BuildOptimizerEngine.PopulateInlineBarWidths(OptimizerSuggestions);
        OptFilterMode = "All";
        RefreshFilteredOptimizerSuggestions();
        SelectedOptimizerSuggestion = FilteredOptimizerSuggestions.FirstOrDefault();
        RefreshOptimizerPreviewAndDiff();
    }

    private void RefreshOptimizerPreviewAndDiff()
    {
        if (_optBaselineEval is null)
        {
            ActiveCharacterDiffs.Clear();
            HasActiveDiffs = false;
            ResetOptimizerTelemetryStrings();
            return;
        }

        var active = GetActiveDiffPerturbations(out bool isPreview);
        PoBEvalResult curEv = _optBaselineEval;
        if (active.Count > 0)
        {
            curEv = !isPreview && _optLastAppliedEval is not null
                ? _optLastAppliedEval
                : (active[0].PreviewEval ?? new PoBEvalResult
                {
                    Success = true,
                    CombinedDps = active[0].NewDps > 0 ? active[0].NewDps : _optBaselineEval.CombinedDps,
                    EffectiveHealthPool = active[0].NewEhp > 0 ? active[0].NewEhp : _optBaselineEval.EffectiveHealthPool,
                    PhysMaxHit = _optBaselineEval.PhysMaxHit,
                    EleMaxHit = _optBaselineEval.EleMaxHit,
                    ChaosMaxHit = _optBaselineEval.ChaosMaxHit,
                    FireResist = _optBaselineEval.FireResist,
                    ColdResist = _optBaselineEval.ColdResist,
                    LightningResist = _optBaselineEval.LightningResist,
                    ChaosResist = _optBaselineEval.ChaosResist,
                    ManaUnreserved = _optBaselineEval.ManaUnreserved,
                    ManaCost = _optBaselineEval.ManaCost
                });
        }

        UpdateOptimizerKpiStrip(_optBaselineEval, curEv, active, isPreview);

        ActiveCharacterDiffs.Clear();
        if (_importedCharacter is not null && active.Count > 0)
        {
            var items = _buildOptimizer is not null
                ? _buildOptimizer.BuildCharacterDiffItems(_importedCharacter, active, CurrentDivineRate)
                : BuildOptimizerEngine.BuildCharacterDiffItems(_importedCharacter, active, divineRate: CurrentDivineRate);
            foreach (var item in items)
                ActiveCharacterDiffs.Add(item);
        }
        HasActiveDiffs = ActiveCharacterDiffs.Count > 0;

        if (active.Count == 0)
        {
            OptDiffModeBadge = "Baseline";
            OptDiffModeTag = "Neutral";
            OptDiffTitle = "No changes active";
            OptDiffCostSummary = "Select any upgrade row to inspect its exact diff";
        }
        else
        {
            double totC = active.Sum(a => a.ChaosCost);
            int totR = active.Sum(a => a.RegretCost);
            double divRate = CurrentDivineRate;
            string costStr = totC <= 0.5 ? "Free"
                : totC >= divRate ? $"{totC / Math.Max(1.0, divRate):0.#}d ({totC:N0}c)"
                : $"{totC:N0}c";
            OptDiffCostSummary = totR > 0 ? $"Cost: {costStr} · {totR} Regrets" : $"Cost: {costStr}";

            if (isPreview)
            {
                OptDiffModeBadge = "Previewing";
                OptDiffModeTag = "Preview";
                OptDiffTitle = active[0].Title;
            }
            else
            {
                OptDiffModeBadge = $"Applied ({active.Count})";
                OptDiffModeTag = "Applied";
                OptDiffTitle = active.Count == 1 ? active[0].Title : $"{active.Count} Stacked Upgrades";
            }
        }
    }

    private void ResetOptimizerTelemetryStrings()
    {
        OptBaselineDpsText = "—"; OptAfterDpsText = "—"; OptDeltaDpsText = ""; OptDpsDeltaTag = "Neutral";
        OptDpsBreakdownTooltip = "Path of Building Full DPS breakdown";
        OptBaselineEhpText = "—"; OptAfterEhpText = "—"; OptDeltaEhpText = ""; OptEhpDeltaTag = "Neutral";
        OptAfterMaxHitText = "—"; OptBaseMaxHitText = "Phys / Ele"; OptDeltaMaxHitText = ""; OptMaxHitDeltaTag = "Neutral";
        OptMinResText = "—"; OptMinResSubText = "Target 75%"; OptMinResTag = "Neutral";
        OptManaText = "—"; OptManaSubText = "Live PoB check"; OptManaTag = "Neutral";
        OptDiffModeBadge = "Baseline"; OptDiffModeTag = "Neutral";
        OptDiffTitle = "No changes active"; OptDiffCostSummary = "No changes selected";
    }

    private void UpdateOptimizerKpiStrip(PoBEvalResult baseEv, PoBEvalResult curEv, List<BuildPerturbation> active, bool isPreview = false)
    {
        static string Fmt(double v) =>
            v >= 1_000_000 ? $"{v / 1_000_000.0:0.##}M" :
            v >= 1_000 ? $"{v / 1_000.0:0.#}k" : $"{v:0}";

        bool hasChange = active.Count > 0;

        // 1. PoB Full DPS
        OptBaselineDpsText = Fmt(baseEv.CombinedDps);
        OptAfterDpsText = Fmt(curEv.CombinedDps);
        double dDps = baseEv.CombinedDps > 1 ? (curEv.CombinedDps / baseEv.CombinedDps - 1.0) * 100.0 : 0;
        OptDeltaDpsText = !hasChange ? "Baseline" : $"{dDps:+0.0;-0.0;0.0}%";
        OptDpsDeltaTag = !hasChange ? "Neutral" : dDps >= 0.1 ? "Pos" : dDps <= -0.1 ? "Neg" : "Neutral";
        if (curEv.SkillDpsBreakdown is { Count: > 0 })
        {
            double tot = Math.Max(1.0, curEv.SkillDpsBreakdown.Sum(x => x.Dps));
            OptDpsBreakdownTooltip = $"PoB Full DPS: {curEv.CombinedDps:N0}\n"
                + string.Join("\n", curEv.SkillDpsBreakdown
                    .OrderByDescending(x => x.Dps)
                    .Select(x => $"  • {x.CompactLine} ({x.Dps / tot * 100.0:0}%)"));
        }
        else
        {
            OptDpsBreakdownTooltip = $"PoB Full DPS: {curEv.CombinedDps:N0}";
        }

        // 2. Effective HP
        OptBaselineEhpText = Fmt(baseEv.EffectiveHealthPool);
        OptAfterEhpText = Fmt(curEv.EffectiveHealthPool);
        double dEhp = baseEv.EffectiveHealthPool > 1 ? (curEv.EffectiveHealthPool / baseEv.EffectiveHealthPool - 1.0) * 100.0 : 0;
        OptDeltaEhpText = !hasChange ? "Baseline" : $"{dEhp:+0.0;-0.0;0.0}%";
        OptEhpDeltaTag = !hasChange ? "Neutral" : dEhp >= 0.5 ? "Pos" : dEhp <= -0.5 ? "Neg" : "Neutral";

        // 3. Bottleneck Max Hit (Phys / Ele)
        double basePhys = baseEv.PhysMaxHit;
        double baseEle = baseEv.EleMaxHit;
        double curPhys = curEv.PhysMaxHit;
        double curEle = curEv.EleMaxHit;
        OptAfterMaxHitText = $"{Fmt(curPhys)} / {Fmt(curEle)}";
        OptBaseMaxHitText = $"Base: {Fmt(basePhys)} / {Fmt(baseEle)}";
        double baseBottle = Math.Min(basePhys, baseEle);
        double curBottle = Math.Min(curPhys, curEle);
        double dBottle = baseBottle > 1 ? (curBottle / baseBottle - 1.0) * 100.0 : 0;
        OptDeltaMaxHitText = !hasChange ? "Phys / Ele" : $"{dBottle:+0.0;-0.0;0.0}%";
        OptMaxHitDeltaTag = !hasChange ? "Neutral" : dBottle >= 1.0 ? "Pos" : dBottle <= -3.0 ? "Neg" : "Neutral";

        // 4. Lowest Elemental Resist (+ Chaos subtext)
        double baseMinRes = Math.Min(baseEv.FireResist, Math.Min(baseEv.ColdResist, baseEv.LightningResist));
        double curMinRes = Math.Min(curEv.FireResist, Math.Min(curEv.ColdResist, curEv.LightningResist));
        OptMinResText = hasChange && Math.Abs(curMinRes - baseMinRes) >= 0.5
            ? $"{baseMinRes:0}% → {curMinRes:0}%"
            : $"{curMinRes:0}%";
        OptMinResSubText = $"Chaos {curEv.ChaosResist:0}%";
        OptMinResTag = curMinRes < 74.5 ? "Warn" : (hasChange && curMinRes > baseMinRes + 0.5 ? "Pos" : "Neutral");

        // 5. Unreserved Mana
        OptManaText = hasChange && Math.Abs(curEv.ManaUnreserved - baseEv.ManaUnreserved) >= 1.0
            ? $"{baseEv.ManaUnreserved:0} → {curEv.ManaUnreserved:0}"
            : $"{curEv.ManaUnreserved:0}";
        OptManaSubText = curEv.ManaCost > 0.5 ? $"Skill cost: {curEv.ManaCost:0}" : "Live PoB check";
        OptManaTag = curEv.ManaUnreserved < 0 ? "Neg"
            : (curEv.ManaUnreserved < Math.Max(15.0, curEv.ManaCost * 1.1) ? "Warn" : "Neutral");

        if (hasChange && !isPreview)
        {
            double totC = active.Sum(a => a.ChaosCost);
            int totR = active.Sum(a => a.RegretCost);
            double divRate = CurrentDivineRate;
            string costStr = totC <= 0.5 ? "Free"
                : totC >= divRate ? $"{totC / Math.Max(1.0, divRate):0.#}d ({totC:N0}c)"
                : $"{totC:N0}c";
            OptAppliedSummaryText = $"Applied {active.Count} upgrade{(active.Count == 1 ? "" : "s")} · Cost: {costStr} · Regrets: {totR}";
        }
    }

    [RelayCommand]
    private void ResetPoBConfig()
    {
        ApplyPoBConfigToViewModel(new PoBConfigState());
        StatusMessage = "Reset PoB Configuration tab to Pinnacle Boss defaults.";
    }

    private void ApplyPoBConfigToViewModel(PoBConfigState c)
    {
        SelectedBossPreset = c.EnemyIsBoss switch
        {
            "None" => "None",
            "Boss" => "Standard Boss",
            "Uber" => "Uber Pinnacle",
            _ => "Guardian / Pinnacle"
        };
        CfgPowerCharges = c.UsePowerCharges;
        CfgFrenzyCharges = c.UseFrenzyCharges;
        CfgEnduranceCharges = c.UseEnduranceCharges;
        CfgOnslaught = c.BuffOnslaught;
        CfgUnholyMight = c.BuffUnholyMight;
        CfgTailwind = c.BuffTailwind;
        CfgFullLife = c.ConditionFullLife;
        CfgLowLife = c.ConditionLowLife;
        CfgLeeching = c.ConditionLeeching;
        CfgConsecratedGround = c.ConditionOnConsecratedGround;
        CfgEnemyChilled = c.ConditionEnemyChilled;
        CfgEnemyFrozen = c.ConditionEnemyFrozen;
        CfgEnemyShocked = c.ConditionEnemyShocked;
        CfgShockEffectPct = Math.Clamp(c.ShockEffectPct, 0, 100);
        CfgEnemyIgnited = c.ConditionEnemyIgnited;
        CfgEnemyBleeding = c.ConditionEnemyBleeding;
        CfgEnemyPoisoned = c.ConditionEnemyPoisoned;
        CfgEnemyIntimidated = c.ConditionEnemyIntimidated;
        CfgEnemyUnnerved = c.ConditionEnemyUnnerved;
        CfgEnemyCoveredInAsh = c.ConditionEnemyCoveredInAsh;
        CfgEnemyMaimed = c.ConditionEnemyMaimed;
        CfgWitheredStacks = Math.Clamp(c.WitheredStacks, 0, 15);
        CfgCustomMods = c.CustomMods;
    }

    public PoBConfigState BuildPoBConfigState()
    {
        string bossKey = SelectedBossPreset switch
        {
            "None" => "None",
            "Standard Boss" => "Boss",
            "Uber Pinnacle" => "Uber",
            _ => "Pinnacle"
        };
        return new PoBConfigState
        {
            EnemyIsBoss = bossKey,
            UsePowerCharges = CfgPowerCharges,
            UseFrenzyCharges = CfgFrenzyCharges,
            UseEnduranceCharges = CfgEnduranceCharges,
            BuffOnslaught = CfgOnslaught,
            BuffUnholyMight = CfgUnholyMight,
            BuffTailwind = CfgTailwind,
            ConditionFullLife = CfgFullLife,
            ConditionLowLife = CfgLowLife,
            ConditionLeeching = CfgLeeching,
            ConditionOnConsecratedGround = CfgConsecratedGround,
            ConditionEnemyChilled = CfgEnemyChilled,
            ConditionEnemyFrozen = CfgEnemyFrozen,
            ConditionEnemyShocked = CfgEnemyShocked,
            ShockEffectPct = Math.Clamp((int)(CfgShockEffectPct ?? 15m), 0, 100),
            ConditionEnemyIgnited = CfgEnemyIgnited,
            ConditionEnemyBleeding = CfgEnemyBleeding,
            ConditionEnemyPoisoned = CfgEnemyPoisoned,
            ConditionEnemyIntimidated = CfgEnemyIntimidated,
            ConditionEnemyUnnerved = CfgEnemyUnnerved,
            ConditionEnemyCoveredInAsh = CfgEnemyCoveredInAsh,
            ConditionEnemyMaimed = CfgEnemyMaimed,
            WitheredStacks = Math.Clamp((int)(CfgWitheredStacks ?? 0m), 0, 15),
            CustomMods = CfgCustomMods ?? ""
        };
    }

    private string BuildReadyStatusMessage()
    {
        if (_allBuilds.Count > 0 && _currentEconomy is not null)
            return $"Ready · {_allBuilds.Count} cached builds · {_currentEconomy.League} prices loaded.";
        if (_currentEconomy is not null)
            return $"Ready · {_currentEconomy.League} prices loaded. Click Draft Builds to explore.";
        return "Ready. Click Refresh Prices to load current league economy.";
    }

    public Task WaitForBackgroundWarmupAsync()
        => _pobPool?.BackgroundWarmupTask ?? Task.CompletedTask;

    /// <summary>
    /// Clears previously restored UI build rows so live demo recordings show the authentic
    /// fresh-launch state (empty Build Finder -> Refresh Prices -> Draft Builds -> results pop in).
    /// Does not modify SQLite eval cache on disk.
    /// </summary>
    public void ResetDisplayedBuildsForDemo()
    {
        _finderBuilds.Clear();
        _planBuilds.Clear();
        _allBuilds.Clear();
        FilteredBuilds.Clear();
        SelectedBuild = null;
        RefreshArchetypeDiscovery();
        ChartNeedsRefresh?.Invoke(true);
    }

    public async Task InitializeAsync()
    {
        BeginActivity("Starting Path of Building engine...", indeterminate: true, initialPercent: 10);
        try
        {
            var prof = ParsePerformanceProfile(SelectedPerformanceProfile);
            int workers = DynamicCpuScheduler.ComputeOptimalWorkerCount(profile: prof);
            // Guard late async Progress<T> posts so startup messages can never overwrite final Ready status
            var prog = new Progress<string>(msg =>
            {
                if (IsBusy && !IsEngineReady)
                    StatusMessage = msg;
            });

            // Staged startup: Worker 0 boots immediately (~5s) so the UI becomes interactive fast;
            // remaining workers warm in the background and join the pool seamlessly.
            _pobPool = await PoBWorkerPool.CreateAsync(workers, progress: prog, waitForAllWorkers: false, profile: prof);
            HardwareSummaryText = _pobPool.CpuScheduler.HardwareSummary;
            _optimizer = new SlotOptimizerEngine(_pobPool, _evalCache);
            _buildOptimizer = new BuildOptimizerEngine(_pobPool, _optimizer?.Posterior);

            AdvanceProgress(65, "Loading Path of Building skill & item catalog...");
            _catalog = _evalCache.TryLoadCatalog(_pobPool.CatalogCacheKey);
            if (_catalog is null)
            {
                _catalog = await _pobPool.LoadCatalogAsync();
                _evalCache.SaveCatalog(_pobPool.CatalogCacheKey, _catalog);
            }

            // Load PoE-agnostic Algebraic Universe from SQLite cache immediately (~90ms),
            // or warm it silently in the background on first launch so TTI never regresses!
            var cachedAlg = _evalCache.TryLoadAlgebraicUniverse(_pobPool.CatalogCacheKey);
            if (cachedAlg is not null)
            {
                _algebraicCategory = new StatCouplingCategory(cachedAlg);
                if (_optimizer is not null) _optimizer.AlgebraicCategory = _algebraicCategory;
                if (_buildOptimizer is not null) _buildOptimizer.AlgebraicCategory = _algebraicCategory;
            }
            else
            {
                var poolRef = _pobPool;
                string algKey = _pobPool.CatalogCacheKey;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var exported = await poolRef.ExportAlgebraicUniverseAsync();
                        _evalCache.SaveAlgebraicUniverse(algKey, exported);
                        var cat = new StatCouplingCategory(exported);
                        _algebraicCategory = cat;
                        if (_optimizer is not null) _optimizer.AlgebraicCategory = cat;
                        if (_buildOptimizer is not null) _buildOptimizer.AlgebraicCategory = cat;
                    }
                    catch { /* Non-fatal background cache warmup */ }
                });
            }

            int playableSkills = _catalog.ActiveSkills.Count(x => !x.IsMinion);
            AboutPoBVersionText = $"Path of Building Community {_catalog.PoBVersion}";

            // Default MaxSkillsToEvaluate to ALL playable skills (maximum)
            MaxSkillsLimit = Math.Max(1, playableSkills);
            MaxSkillsToEvaluate = MaxSkillsLimit;
            RebuildSkillFilterSuggestions();

            void UpdateCatalogBadge(int ready, int total)
            {
                string workerNote = ready < total ? $"warming {ready}/{total} workers" : $"{total} workers";
                CatalogSummary = $"PoB {_catalog.PoBVersion} · {playableSkills} skills · {_catalog.Uniques.Count} uniques · {workerNote}";
                if (ready >= total && !IsBusy && IsEngineReady
                    && StatusMessage.Contains("warming", StringComparison.OrdinalIgnoreCase))
                {
                    StatusMessage = BuildReadyStatusMessage();
                }
            }
            UpdateCatalogBadge(_pobPool.ReadyWorkerCount, _pobPool.WorkerCount);
            _pobPool.WorkerWarmupProgressed += (ready, total) =>
            {
                if (Avalonia.Application.Current is not null)
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => UpdateCatalogBadge(ready, total));
                else
                    UpdateCatalogBadge(ready, total);
            };

            AdvanceProgress(85, "Applying market prices...");

            // Re-apply already-loaded offline economy snapshot onto the live PoB catalog (zero network)
            if (_currentEconomy is not null)
                EconomyRepository.ApplySnapshotPrices(_catalog, _currentEconomy);

            RefreshArchetypeDiscovery();

            // Quietly discover active leagues from poe.ninja index-state in background
            _ = Task.Run(async () =>
            {
                var leagues = await _ninjaClient.FetchActiveLeaguesAsync();
                if (leagues.Count > 0)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        var cur = SelectedLeague;
                        AvailableLeagues.Clear();
                        foreach (var l in leagues) AvailableLeagues.Add(l);
                        SelectedLeague = AvailableLeagues.Contains(cur) ? cur : AvailableLeagues[0];
                    });
                }
            });

            IsEngineReady = true;
            AdvanceProgress(100);

            // Quiet, zero-nag background update check (never shows errors if offline or unpublished)
            _ = Task.Run(async () =>
            {
                var res = await PoESlotOptimizer.Core.Services.UpdateCheckerService.CheckForUpdatesAsync(AppVersionDisplay);
                if (res.CheckedSuccessfully && Avalonia.Application.Current is not null)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        IsUpdateAvailable = res.UpdateAvailable;
                        LatestReleaseUrl = res.ReleaseUrl;
                        UpdateStatusText = res.StatusText;
                        if (res.UpdateAvailable)
                            UpdateButtonLabel = $"Update v{res.LatestVersion}";
                    });
                }
            });
            StatusMessage = BuildReadyStatusMessage();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Startup failed: {ex.Message}";
        }
        finally
        {
            EndActivity();
        }
    }

    /// <summary>
    /// Allows headless UI audit tests to seed synthetic builds without booting LuaJIT.
    /// </summary>
    public void LoadBuildsForTest(IEnumerable<EvaluatedBuild> builds, bool persist = false)
    {
        _finderBuilds = builds.ToList();
        _allBuilds = _finderBuilds;
        SlotOptimizerEngine.MarkParetoFrontier(_allBuilds);
        RebuildSkillFilterSuggestions();
        if (persist) _evalCache.SaveLastBuilds(_finderBuilds, "Saved test run");
        ApplyBuildFilters();
        RefreshArchetypeDiscovery();
    }

    private void ScheduleDebounced(ref CancellationTokenSource? ctsField, int delayMs, Action action)
    {
        ctsField?.Cancel();
        ctsField?.Dispose();
        ctsField = null;

        if (!UseInputDebounce)
        {
            action();
            return;
        }

        var cts = new CancellationTokenSource();
        ctsField = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs, cts.Token);
                if (cts.IsCancellationRequested) return;
                if (Avalonia.Application.Current is not null)
                    Avalonia.Threading.Dispatcher.UIThread.Post(action);
                else
                    action();
            }
            catch (TaskCanceledException) { }
        });
    }

    private static void CancelDebounce(ref CancellationTokenSource? ctsField)
    {
        ctsField?.Cancel();
        ctsField?.Dispose();
        ctsField = null;
    }

    public void CommitSkillFilterNow()
    {
        CancelDebounce(ref _skillFilterDebounceCts);
        ApplyBuildFilters();
    }

    public void CommitPriceSearchNow()
    {
        CancelDebounce(ref _priceSearchDebounceCts);
        ApplyPriceFilter();
    }

    public void CommitMaxBudgetNow()
    {
        CancelDebounce(ref _maxBudgetDebounceCts);
        if (UseMaxBudget) ApplyBuildFilters();
    }

    [RelayCommand]
    private void ClearSkillFilter()
    {
        SkillFilterText = "";
        CommitSkillFilterNow();
    }

    [RelayCommand]
    private void ClearPriceSearch()
    {
        PriceSearchQuery = "";
        CommitPriceSearchNow();
    }

    partial void OnParetoOnlyChanged(bool value) => ApplyBuildFilters();
    partial void OnSelectedArchetypeChanged(string value) => ApplyBuildFilters();
    partial void OnSelectedChartAxisModeChanged(string value) => ApplyBuildFilters();
    partial void OnUseMaxBudgetChanged(bool value) => ApplyBuildFilters();

    partial void OnSkillFilterTextChanged(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            CommitSkillFilterNow();
        else
            ScheduleDebounced(ref _skillFilterDebounceCts, 250, ApplyBuildFilters);
    }

    partial void OnMaxBudgetChaosChanged(decimal? value)
    {
        if (!UseMaxBudget) return;
        ScheduleDebounced(ref _maxBudgetDebounceCts, 400, () =>
        {
            if (UseMaxBudget) ApplyBuildFilters();
        });
    }

    partial void OnPriceSearchQueryChanged(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            CommitPriceSearchNow();
        else
            ScheduleDebounced(ref _priceSearchDebounceCts, 250, ApplyPriceFilter);
    }

    partial void OnSelectedBuildChanged(EvaluatedBuild? value)
    {
        SelectedBuildSlots.Clear();
        if (value is not null)
        {
            double divRate = Math.Max(1.0, CurrentDivineRate);
            foreach (var slot in value.Slots)
            {
                if (slot.DivinePrice <= 0 && slot.ChaosPrice >= 0.5)
                    slot.DivinePrice = slot.ChaosPrice / divRate;
                SelectedBuildSlots.Add(slot);
            }
        }
        ChartNeedsRefresh?.Invoke(false);
    }

    [RelayCommand]
    private void ResetBuildFilters()
    {
        SkillFilterText = "";
        SelectedArchetype = "All";
        ParetoOnly = false;
        UseMaxBudget = false;
        OneButtonOnly = false;
        ClearConstraintFilters();
        CommitSkillFilterNow();
    }

    [RelayCommand(CanExecute = nameof(CanRunAction))]
    private async Task RefreshEconomyAsync()
    {
        if (_catalog is null) return;

        var latestForLeague = _economyRepo.LoadLatestSnapshot(SelectedLeague);
        var (allowed, remaining) = _ninjaClient.CanRefresh(latestForLeague?.FetchedAtUtc, ForceEconomyRefresh);
        if (!allowed)
        {
            var (footer, tip) = FormatPriceFreshness(latestForLeague?.FetchedAtUtc, remaining, canRefresh: false, DateTime.UtcNow);
            CooldownNote = footer;
            PriceFreshnessTooltip = tip;
            StatusMessage = $"poe.ninja refresh cooldown active ({Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes))} min left). Enable Force Price Refresh in Config & Prices to override.";
            return;
        }

        BeginActivity($"Refreshing {SelectedLeague} prices from poe.ninja...", indeterminate: true, initialPercent: 4);
        _activeCts = new CancellationTokenSource();

        try
        {
            var prog = new Progress<string>(msg =>
            {
                if (msg.StartsWith('[') && msg.IndexOf("%]", StringComparison.Ordinal) is int endIdx && endIdx > 1
                    && int.TryParse(msg.AsSpan(1, endIdx - 1), out int pct))
                {
                    AdvanceProgress(Math.Clamp(pct, 5, 96), msg[(endIdx + 2)..].TrimStart());
                }
                else
                {
                    StatusMessage = msg;
                }
            });

            var snap = await _ninjaClient.FetchSnapshotAsync(SelectedLeague, prog, _activeCts.Token);
            if (snap.TotalItems == 0)
            {
                StatusMessage = $"poe.ninja returned 0 items for '{SelectedLeague}'. Check league name or network.";
                return;
            }

            _economyRepo.SaveSnapshot(snap);
            ApplyLoadedEconomy(snap);
            RefreshSnapshotHistory();
            ForceEconomyRefresh = false;

            AdvanceProgress(100, $"Updated {snap.League} prices ({snap.TotalItems} items · 1 Div = {snap.DivineChaosRate:0.#}c).");
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Price refresh cancelled.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Price refresh failed: {ex.Message}";
        }
        finally
        {
            EndActivity();
            _activeCts?.Dispose();
            _activeCts = null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunAction))]
    private async Task RunOptimizationAsync()
    {
        if (_optimizer is null || _catalog is null) return;

        BeginActivity("Preparing build draft...", initialPercent: 2);
        _activeCts = new CancellationTokenSource();

        try
        {
            await RunOptimizationCoreAsync(progressMin: 2, progressMax: 100, _activeCts.Token);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Draft cancelled.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Draft failed: {ex.Message}";
        }
        finally
        {
            EndActivity();
            _activeCts?.Dispose();
            _activeCts = null;
        }
    }

    private async Task RunOptimizationCoreAsync(double progressMin, double progressMax, CancellationToken ct)
    {
        if (_optimizer is null || _catalog is null) return;

        var settings = BuildOptimizerSettings();
        double span = Math.Max(1.0, progressMax - progressMin);
        var prog = new Progress<(int Done, int Total, string Msg)>(p =>
        {
            double frac = p.Total > 0 ? Math.Clamp((double)p.Done / p.Total, 0.0, 1.0) : 0.0;
            AdvanceProgress(progressMin + frac * span, p.Msg);
        });

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var results = await _optimizer.RunOptimizationAsync(_catalog, _currentEconomy, settings, prog, ct);
        sw.Stop();
        bool isGuidedPlan = _activeArchetypeSeed is { IsEmpty: false };
        if (isGuidedPlan)
        {
            _planBuilds = results;
            _allBuilds = _planBuilds;
        }
        else
        {
            _finderBuilds = results;
            _allBuilds = _finderBuilds;
        }
        SlotOptimizerEngine.MarkParetoFrontier(_allBuilds);
        RebuildSkillFilterSuggestions();
        ApplyBuildFilters();

        int bestValueCount = _allBuilds.Count(b => b.IsParetoOptimal);
        long hits = _evalCache.CacheHits;
        long totalCalls = hits + _evalCache.CacheMisses;
        double hitPct = totalCalls > 0 ? (double)hits / totalCalls * 100.0 : 0.0;
        AdvanceProgress(100);
        string econNote = _currentEconomy is null ? " · no league prices" : $" · {_currentEconomy.League}";
        string archNote = isGuidedPlan ? $" · Plan: {ActiveArchetypeBannerTitle}" : "";
        string summary = $"Drafted {_allBuilds.Count} builds ({bestValueCount} best value) in {sw.Elapsed.TotalSeconds:F1}s · {hitPct:0}% cached{econNote}{archNote}";
        if (!isGuidedPlan)
            _evalCache.SaveLastBuilds(_finderBuilds, summary);
        RefreshArchetypeDiscovery();
        StatusMessage = summary;
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void CancelOperation()
    {
        _activeCts?.Cancel();
        StatusMessage = "Cancelling...";
    }

    [RelayCommand(CanExecute = nameof(CanLoadSnapshot))]
    private void LoadSelectedSnapshot()
    {
        if (SelectedSnapshotSummary is null || _catalog is null) return;
        var snap = _economyRepo.LoadSnapshotById(SelectedSnapshotSummary.Id);
        if (snap is null) return;
        ApplyLoadedEconomy(snap);
        StatusMessage = $"Loaded offline snapshot: {snap.League} ({snap.FetchedAtUtc.ToLocalTime():g}). Re-run optimization to apply these prices.";
    }

    private bool CanClearCache() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanClearCache))]
    private void ClearEvalCache()
    {
        int prevEvals = _evalCache.CachedEvalCount;
        _evalCache.ClearAll();
        _optimizer?.Posterior.Clear();
        _finderBuilds.Clear();
        _planBuilds.Clear();
        _allBuilds = _finderBuilds;
        SelectedBuild = null;
        SelectedBuildSlots.Clear();
        FilteredBuilds.Clear();
        RebuildSkillFilterSuggestions();
        RefreshArchetypeDiscovery();
        ChartNeedsRefresh?.Invoke(true);
        StatusMessage = $"Cleared {prevEvals:N0} cached evaluations. Click Draft Builds for a fresh sweep.";
    }

    public async Task<string?> GeneratePoBExportCodeAsync(EvaluatedBuild build)
    {
        if (_pobPool is null) return null;
        if (!string.IsNullOrWhiteSpace(build.PoBExportCode))
            return build.PoBExportCode;

        string code = await _pobPool.ExportBuildToPoBCodeAsync(build, BuildOptimizerSettings().Baseline);
        if (!string.IsNullOrWhiteSpace(code))
        {
            build.PoBExportCode = code;
            return code;
        }
        return null;
    }

    public OptimizerSettings BuildOptimizerSettings()
    {
        var pobCfg = BuildPoBConfigState();
        return new OptimizerSettings
        {
            UseMaxBudget = UseMaxBudget,
            MaxBudgetChaos = Math.Max(20.0, (double)(MaxBudgetChaos ?? 1500m)),
            MaxSkillsToEvaluate = Math.Clamp((int)(MaxSkillsToEvaluate ?? MaxSkillsLimit), 1, 500),
            MaxUniqueSlots = Math.Clamp((int)(MaxUniqueSlots ?? 4m), 1, 9),
            ExcludeAwakenedGems = ExcludeAwakenedGems,
            ExcludeExceptionalGems = ExcludeExceptionalGems,
            RequireLivePrices = RequireLivePrices,
            HideScarceItems = HideScarceItems,
            AutoSolvePassiveTree = AutoSolvePassiveTree,
            BuildAccuracy = BuildAccuracy,
            BuildClear = BuildClear,
            BuildEhp = BuildEhp,
            EnableFactorGraphCombos = EnableFactorGraphCombos,
            OneButtonOnly = OneButtonOnly,
            SkillFilter = SkillFilterText ?? "",
            ArchetypeFilter = SelectedArchetype,
            ActiveArchetypeSeed = _activeArchetypeSeed is { IsEmpty: false } ? _activeArchetypeSeed.Clone() : null,
            HasImportedCharacter = HasImportedCharacter && _importedCharacter is not null,
            ImportedKeepGearOnly = ImportedKeepGearOnly,
            ImportedWeaponCategory = _importedCharacter?.WeaponBaseCategory ?? "None",
            ImportedUseTwoHand = _importedCharacter?.UseTwoHandBaseline ?? false,
            RareSlotOpportunityTaxPct = (double)(SlotTaxPct ?? 5.0m),
            UncappedResistTaxPerPct = (double)(ResistTaxPerPct ?? 0.25m),
            Constraints = BuildCurrentConstraints(),
            Baseline = new BaselineConfig
            {
                CharacterLevel = _importedCharacter?.Level ?? 90,
                BaselineIncDamagePct = (double)(BaselineIncDamagePct ?? 250m),
                BaselineIncSpeedPct = (double)(BaselineIncSpeedPct ?? 40m),
                BaselineIncCritPct = (double)(BaselineIncCritPct ?? 200m),
                BaselineCritMultiPct = (double)(BaselineCritMultiPct ?? 100m),
                BaselineFlatLife = 250.0,
                IsBossConfig = !pobCfg.EnemyIsBoss.Equals("None", StringComparison.OrdinalIgnoreCase),
                ImportedBuildHash = _importedCharacter?.BuildHash ?? "",
                PoBConfig = pobCfg
            }
        };
    }

    private void ApplyBuildFilters()
    {
        FilteredBuilds.Clear();
        IEnumerable<EvaluatedBuild> q = _allBuilds;

        if (UseMaxBudget)
        {
            double cap = Math.Max(20.0, (double)(MaxBudgetChaos ?? 1500m));
            q = q.Where(b => b.TotalCostChaos <= cap);
        }

        if (!string.IsNullOrWhiteSpace(SkillFilterText))
        {
            string f = SkillFilterText.Trim();
            q = q.Where(b => b.SkillName.Contains(f, StringComparison.OrdinalIgnoreCase)
                             || b.UniquesSummary.Contains(f, StringComparison.OrdinalIgnoreCase)
                             || b.SupportsSummary.Contains(f, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(SelectedArchetype) && !SelectedArchetype.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            q = q.Where(b => b.Archetype.StartsWith(SelectedArchetype, StringComparison.OrdinalIgnoreCase));
        }

        var activeConstraints = BuildCurrentConstraints();
        if (activeConstraints.HasAny)
        {
            q = q.Where(activeConstraints.Matches);
        }

        // Recompute Efficient / Pareto Frontier dynamically for the active constrained slice and axis mode
        var mode = ActiveFrontierAxisMode;
        var sliced = q.ToList();
        SlotOptimizerEngine.MarkParetoFrontier(sliced, mode, activeConstraints);

        IEnumerable<EvaluatedBuild> display = ParetoOnly
            ? sliced.Where(b => b.IsParetoOptimal)
            : sliced;

        IOrderedEnumerable<EvaluatedBuild> ordered = mode switch
        {
            FrontierAxisMode.AllRounder => display.OrderByDescending(x => x.IsParetoOptimal).ThenByDescending(x => x.AllRounderScore).ThenBy(x => x.TotalCostChaos),
            FrontierAxisMode.ChillMapper => display.OrderByDescending(x => x.IsParetoOptimal).ThenByDescending(x => x.MapperScore).ThenByDescending(x => x.EffectiveDps),
            FrontierAxisMode.ScalingVsDpsPerChaos => display.OrderByDescending(x => x.ScalingEfficiency).ThenByDescending(x => x.DpsPerChaos),
            _ => display.OrderByDescending(x => x.IsParetoOptimal).ThenByDescending(x => x.EffectiveDps).ThenBy(x => x.TotalCostChaos)
        };

        foreach (var b in ordered)
            FilteredBuilds.Add(b);

        OnPropertyChanged(nameof(HasActiveBuildFilters));
        OnPropertyChanged(nameof(ShowNoMatchingBuildsEmptyState));

        if (SelectedBuild is null || !FilteredBuilds.Contains(SelectedBuild))
            SelectedBuild = FilteredBuilds.FirstOrDefault();

        ChartNeedsRefresh?.Invoke(true);
    }

    private void ApplyLoadedEconomy(EconomySnapshot snap)
    {
        _currentEconomy = snap;
        HasLiveEconomy = true;
        if (_catalog is not null)
            EconomyRepository.ApplySnapshotPrices(_catalog, snap);

        DivineRateText = $"1 Div = {snap.DivineChaosRate:0.#}c";
        EconomySummary = $"{snap.League} • {snap.TotalItems} prices • Updated {snap.FetchedAtUtc.ToLocalTime():MMM d, HH:mm}";

        var (allowed, rem) = _ninjaClient.CanRefresh(snap.FetchedAtUtc);
        var (footer, tip) = FormatPriceFreshness(snap.FetchedAtUtc, rem, allowed, DateTime.UtcNow);
        CooldownNote = footer;
        PriceFreshnessTooltip = tip;
        RebuildPriceSearchSuggestions();
        ApplyPriceFilter();
        RefreshArchetypeDiscovery();
    }

    // -------------------------------------------------------------------------
    // Archetype Finder & Guided Workbench Logic
    // -------------------------------------------------------------------------
    private bool CanDraftFromWorkbench() => IsEngineReady && !IsBusy && HasWorkbenchChips;

    partial void OnArchetypeClusterSearchChanged(string? value) => ApplyArchetypeClusterFilter();
    partial void OnSelectedArchetypeSortModeChanged(string value) => ApplyArchetypeClusterFilter();

    partial void OnSelectedArchetypeClusterChanged(DiscoveredArchetypeCluster? value)
    {
        if (value is not null)
            LoadClusterIntoWorkbench(value);
    }

    [RelayCommand]
    private void ClearArchetypeClusterSearch()
    {
        ArchetypeClusterSearch = "";
        ApplyArchetypeClusterFilter();
    }

    [RelayCommand]
    private void ClearArchetypePieceInput()
    {
        ArchetypePieceInput = "";
    }

    [RelayCommand]
    private void ClearWorkbenchSeed()
    {
        _workbenchSeed.Name = "Custom Build Plan";
        _workbenchSeed.Chips.Clear();
        WorkbenchTitle = "Custom Build Plan";
        WorkbenchReplacementNote = "";
        HasWorkbenchReplacementNote = false;
        SyncWorkbenchCollections();
        if (HasActiveArchetypeSeed)
            ClearActiveArchetype();
    }

    [RelayCommand(CanExecute = nameof(CanDraftFromWorkbench))]
    private async Task DraftFromWorkbenchAsync()
    {
        if (_workbenchSeed.IsEmpty) return;
        ApplyWorkbenchAsActiveArchetype();
        SelectedTabIndex = 0; // Stay right on unified Drafter workspace
        if (_optimizer is not null && _catalog is not null && !IsBusy)
            await RunOptimizationAsync();
    }

    [RelayCommand]
    private void EditActiveArchetype()
    {
        if (_activeArchetypeSeed is { IsEmpty: false })
        {
            _workbenchSeed.Name = _activeArchetypeSeed.Name;
            _workbenchSeed.Chips = _activeArchetypeSeed.Chips.ToList();
            WorkbenchTitle = string.IsNullOrWhiteSpace(_workbenchSeed.Name) ? "Custom Build Plan" : _workbenchSeed.Name;
            SyncWorkbenchCollections();
        }
        SelectedTabIndex = 0; // Stay right on unified Drafter workspace
    }

    [RelayCommand]
    private void ClearActiveArchetype()
    {
        _activeArchetypeSeed = null;
        _planBuilds.Clear();
        ActiveArchetypeChips.Clear();
        ActiveArchetypeBannerTitle = "";
        OnPropertyChanged(nameof(HasActiveArchetypeSeed));

        // Instantly restore the cached open-ended Build Finder sweep (0 ms, zero lost results!)
        _allBuilds = _finderBuilds;
        SlotOptimizerEngine.MarkParetoFrontier(_allBuilds, ActiveFrontierAxisMode);
        RebuildSkillFilterSuggestions();
        ApplyBuildFilters();
        RefreshArchetypeDiscovery();

        StatusMessage = _finderBuilds.Count > 0
            ? $"Cleared build plan. Restored {_finderBuilds.Count} Build Finder results."
            : "Cleared build plan. Click Draft Builds to search all skills.";
    }

    public void ApplyWorkbenchAsActiveArchetype()
    {
        if (_workbenchSeed.IsEmpty)
        {
            ClearActiveArchetype();
            return;
        }
        _activeArchetypeSeed = _workbenchSeed.Clone();
        ActiveArchetypeChips.Clear();
        foreach (var c in _activeArchetypeSeed.Chips)
            ActiveArchetypeChips.Add(c);
        ActiveArchetypeBannerTitle = string.IsNullOrWhiteSpace(_activeArchetypeSeed.Name)
            || _activeArchetypeSeed.Name is "Custom Archetype" or "Custom Build Plan"
            ? _activeArchetypeSeed.SummaryLine
            : _activeArchetypeSeed.Name;
        OnPropertyChanged(nameof(HasActiveArchetypeSeed));
    }

    public void LoadClusterIntoWorkbench(DiscoveredArchetypeCluster cluster)
    {
        _workbenchSeed.Name = cluster.Name;
        _workbenchSeed.Chips = cluster.Chips.ToList();
        WorkbenchTitle = cluster.Name;
        WorkbenchReplacementNote = "";
        HasWorkbenchReplacementNote = false;
        SyncWorkbenchCollections();
    }

    public async Task DraftFromClusterAsync(DiscoveredArchetypeCluster cluster)
    {
        LoadClusterIntoWorkbench(cluster);
        await DraftFromWorkbenchAsync();
    }

    public void AddChipToWorkbench(ArchetypeChip chip)
    {
        var (changed, replacedNote) = _workbenchSeed.TryAddChip(chip);
        if (!changed) return;
        if (string.IsNullOrWhiteSpace(_workbenchSeed.Name) || _workbenchSeed.Name is "Custom Archetype" or "Custom Build Plan")
            WorkbenchTitle = "Custom Build Plan";
        WorkbenchReplacementNote = replacedNote ?? "";
        HasWorkbenchReplacementNote = !string.IsNullOrWhiteSpace(replacedNote);
        SyncWorkbenchCollections();
    }

    public void RemoveChipFromWorkbench(ArchetypeChip chip)
    {
        if (!_workbenchSeed.RemoveChip(chip)) return;
        WorkbenchReplacementNote = "";
        HasWorkbenchReplacementNote = false;
        SyncWorkbenchCollections();
        if (_workbenchSeed.IsEmpty && HasActiveArchetypeSeed)
            ClearActiveArchetype();
    }

    public void CommitArchetypePieceInput()
    {
        string raw = (ArchetypePieceInput ?? "").Trim();
        if (string.IsNullOrEmpty(raw)) return;

        ArchetypeChip? matched = null;
        if (_pieceOptionByDisplay.TryGetValue(raw, out var exact))
        {
            matched = exact;
        }
        else
        {
            var found = ArchetypePieceOptions.FirstOrDefault(o =>
                o.Chip.DisplayLabel.Equals(raw, StringComparison.OrdinalIgnoreCase)
                || o.Chip.Key.Equals(raw, StringComparison.OrdinalIgnoreCase))
                ?? ArchetypePieceOptions.FirstOrDefault(o =>
                    o.SearchDisplay.Contains(raw, StringComparison.OrdinalIgnoreCase));
            matched = found?.Chip;
        }

        if (matched is not null)
        {
            AddChipToWorkbench(matched);
            ArchetypePieceInput = "";
        }
    }

    private List<EvaluatedBuild> GetAllKnownProvenBuilds()
    {
        if (_planBuilds.Count == 0) return _finderBuilds;
        if (_finderBuilds.Count == 0) return _planBuilds;
        var merged = new List<EvaluatedBuild>(_finderBuilds.Count + _planBuilds.Count);
        merged.AddRange(_finderBuilds);
        merged.AddRange(_planBuilds);
        return merged;
    }

    public void RefreshArchetypeDiscovery()
    {
        double divRate = _currentEconomy?.DivineChaosRate ?? 150.0;
        var provenPool = GetAllKnownProvenBuilds();
        _allDiscoveredArchetypes = ArchetypeDiscoveryEngine.DiscoverClusters(_catalog, provenPool, divRate, _algebraicCategory);

        var options = ArchetypeDiscoveryEngine.BuildAutoCompleteCatalog(_catalog, _algebraicCategory);
        ArchetypePieceOptions.Clear();
        _pieceOptionByDisplay.Clear();
        foreach (var opt in options)
        {
            ArchetypePieceOptions.Add(opt);
            _pieceOptionByDisplay[opt.SearchDisplay] = opt.Chip;
        }

        var clusterSug = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cl in _allDiscoveredArchetypes)
        {
            clusterSug.Add(cl.Name);
            clusterSug.Add(cl.Category);
            foreach (var c in cl.Chips) clusterSug.Add(c.DisplayLabel);
            foreach (var sk in cl.TopSkills) clusterSug.Add(sk);
        }
        ArchetypeClusterSearchSuggestions.Clear();
        foreach (var s in clusterSug.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            ArchetypeClusterSearchSuggestions.Add(s);

        ApplyArchetypeClusterFilter();
        SyncWorkbenchCollections();
    }

    private void ApplyArchetypeClusterFilter()
    {
        // Strictly data-driven: only surface build cores backed by actual PoB-verified drafted builds.
        // Never invent or pre-populate a-priori "starter cores" before Draft Builds has run!
        IEnumerable<DiscoveredArchetypeCluster> q = _allDiscoveredArchetypes.Where(cl => cl.HasProvenBuilds);
        if (!string.IsNullOrWhiteSpace(ArchetypeClusterSearch))
        {
            string f = ArchetypeClusterSearch.Trim();
            q = q.Where(cl =>
                cl.Name.Contains(f, StringComparison.OrdinalIgnoreCase)
                || cl.Category.Contains(f, StringComparison.OrdinalIgnoreCase)
                || cl.WhyItWorks.Contains(f, StringComparison.OrdinalIgnoreCase)
                || cl.Chips.Any(c => c.DisplayLabel.Contains(f, StringComparison.OrdinalIgnoreCase))
                || cl.TopSkills.Any(s => s.Contains(f, StringComparison.OrdinalIgnoreCase)));
        }

        IOrderedEnumerable<DiscoveredArchetypeCluster> ordered = SelectedArchetypeSortMode switch
        {
            "Best Value (DPS/c)" => q.OrderByDescending(c => c.BestValueDpsPerChaos).ThenBy(c => c.CoreCostChaos),
            "Cheapest Core" => q.OrderBy(c => c.CoreCostChaos).ThenByDescending(c => c.BestPoBDps),
            "Most Proven Builds" => q.OrderByDescending(c => c.ProvenBuildCount).ThenByDescending(c => c.BestPoBDps),
            _ => q.OrderByDescending(c => c.BestPoBDps).ThenBy(c => c.CoreCostChaos)
        };

        DiscoveredArchetypes.Clear();
        foreach (var cl in ordered.Take(12))
            DiscoveredArchetypes.Add(cl);

        OnPropertyChanged(nameof(HasDiscoveredCores));
        OnPropertyChanged(nameof(ShowDiscoveredCorePills));
        OnPropertyChanged(nameof(ShowPreDraftCoreHint));
    }

    private void SyncWorkbenchCollections()
    {
        WorkbenchChips.Clear();
        foreach (var c in _workbenchSeed.Chips)
            WorkbenchChips.Add(c);
        HasWorkbenchChips = WorkbenchChips.Count > 0;

        double divRate = _currentEconomy?.DivineChaosRate ?? 150.0;
        var companions = ArchetypeDiscoveryEngine.SuggestCompanions(_workbenchSeed, _catalog, GetAllKnownProvenBuilds(), divRate, _algebraicCategory);

        CompanionUniques.Clear();
        foreach (var u in companions.CompanionUniques) CompanionUniques.Add(u);

        CompanionMechanics.Clear();
        foreach (var m in companions.CompanionMechanics) CompanionMechanics.Add(m);

        CompatibleArchetypeSkills.Clear();
        foreach (var s in companions.CompatibleSkills) CompatibleArchetypeSkills.Add(s);

        double coreC = companions.EstimatedCoreCostChaos;
        WorkbenchCoreCostText = coreC <= 1.0
            ? "Core Cost: Rares / <5c"
            : coreC >= divRate
                ? $"Core Cost: {coreC / divRate:0.#}d ({coreC:N0}c)"
                : $"Core Cost: {coreC:N0}c";
        WorkbenchNarrative = companions.SynergyNarrative;
    }

    private void RebuildSkillFilterSuggestions()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in _allBuilds)
        {
            if (!string.IsNullOrWhiteSpace(b.SkillName)) names.Add(b.SkillName);
            foreach (var slot in b.Slots)
            {
                if (!string.Equals(slot.Kind, "Baseline Rare", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(slot.Kind, "Active", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(slot.Name))
                    names.Add(slot.Name);
            }
            if (!string.IsNullOrWhiteSpace(b.UniquesSummary) && !b.UniquesSummary.StartsWith("("))
            {
                foreach (var u in b.UniquesSummary.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    names.Add(u);
            }
            if (!string.IsNullOrWhiteSpace(b.SupportsSummary))
            {
                foreach (var s in b.SupportsSummary.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    names.Add(s);
            }
        }
        if (_catalog is not null)
        {
            foreach (var s in _catalog.ActiveSkills)
                if (!s.IsMinion && !string.IsNullOrWhiteSpace(s.Name)) names.Add(s.Name);
            foreach (var u in _catalog.Uniques)
                if (!string.IsNullOrWhiteSpace(u.Name)) names.Add(u.Name);
            foreach (var sup in _catalog.SupportGems)
                if (!string.IsNullOrWhiteSpace(sup.Name)) names.Add(sup.Name);
        }

        SkillFilterSuggestions.Clear();
        foreach (var n in names.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            SkillFilterSuggestions.Add(n);
    }

    private void RebuildPriceSearchSuggestions()
    {
        PriceSearchSuggestions.Clear();
        if (_currentEconomy is null) return;

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _currentEconomy.UniquePrices.Values)
            if (!string.IsNullOrWhiteSpace(p.Name)) names.Add(p.Name);
        foreach (var p in _currentEconomy.GemPrices.Values)
            if (!string.IsNullOrWhiteSpace(p.Name)) names.Add(p.Name);

        foreach (var n in names.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            PriceSearchSuggestions.Add(n);
    }

    private void RefreshSnapshotHistory()
    {
        SnapshotHistory.Clear();
        foreach (var s in _economyRepo.ListSnapshots(limit: 30))
            SnapshotHistory.Add(s);
    }

    private void ApplyPriceFilter()
    {
        FilteredPrices.Clear();
        if (_currentEconomy is null) return;

        var all = _currentEconomy.UniquePrices.Values
            .Concat(_currentEconomy.GemPrices.Values);

        if (!string.IsNullOrWhiteSpace(PriceSearchQuery))
        {
            string q = PriceSearchQuery.Trim();
            all = all.Where(p =>
                p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                || p.BaseType.Contains(q, StringComparison.OrdinalIgnoreCase)
                || p.Category.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var p in all.OrderByDescending(x => x.ChaosValue).Take(250))
            FilteredPrices.Add(p);
    }

    public void Dispose()
    {
        CancelDebounce(ref _skillFilterDebounceCts);
        CancelDebounce(ref _priceSearchDebounceCts);
        CancelDebounce(ref _maxBudgetDebounceCts);
        _elapsedTimerCts?.Cancel();
        _elapsedTimerCts?.Dispose();
        _activeCts?.Cancel();
        _activeCts?.Dispose();
        try { _evalCache.FlushPendingWrites(); } catch { }
        _pobPool?.Dispose();
        _ninjaClient.Dispose();
    }
}
