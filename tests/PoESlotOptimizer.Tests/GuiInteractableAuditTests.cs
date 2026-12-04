using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PoESlotOptimizer.App.ViewModels;
using PoESlotOptimizer.App.Views;
using PoESlotOptimizer.Core.Models;
using Xunit;
using Xunit.Abstractions;

namespace PoESlotOptimizer.Tests;

/// <summary>
/// Automated audit of EVERY interactable control in MainWindow.axaml and MainViewModel.
/// Prevents broken Avalonia bindings (e.g., NumericUpDown bound to int instead of decimal?),
/// missing commands, dead CanExecute states, or unresponsive filters.
/// </summary>
public class GuiInteractableAuditTests
{
    private readonly ITestOutputHelper _output;

    public GuiInteractableAuditTests(ITestOutputHelper output) => _output = output;

    private static string LocateMainWindowXaml()
    {
        string path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "PoESlotOptimizer.App", "Views", "MainWindow.axaml"));
        Assert.True(File.Exists(path), $"MainWindow.axaml not found at {path}");
        return path;
    }

    [Fact]
    public void AuditAllMainWindowInteractables_BindingsTypesAndHandlersAreValid()
    {
        var doc = XDocument.Load(LocateMainWindowXaml());
        var vmType = typeof(MainViewModel);
        var winType = typeof(MainWindow);

        var interactableTags = new HashSet<string>
        {
            "Button", "CheckBox", "ToggleSwitch", "ComboBox", "NumericUpDown", "TextBox", "AutoCompleteBox", "DataGrid", "TabControl"
        };

        var bindingRx = new Regex(@"\{Binding\s+(?:Path=)?([A-Za-z0-9_.]+)", RegexOptions.Compiled);
        int auditedCount = 0;

        foreach (var el in doc.Descendants())
        {
            string tag = el.Name.LocalName;
            if (!interactableTags.Contains(tag)) continue;

            auditedCount++;
            string name = el.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value ?? $"(unnamed {tag})";

            // 1. Every Button must have a valid Command binding, Click handler on MainWindow, OR an attached Button.Flyout
            if (tag == "Button")
            {
                string? cmdAttr = el.Attribute("Command")?.Value;
                string? clickAttr = el.Attribute("Click")?.Value;
                bool hasFlyout = el.Elements().Any(c => c.Name.LocalName == "Button.Flyout");
                Assert.True(!string.IsNullOrWhiteSpace(cmdAttr) || !string.IsNullOrWhiteSpace(clickAttr) || hasFlyout,
                    $"Button '{name}' has neither Command, Click handler, nor Flyout!");

                if (!string.IsNullOrWhiteSpace(cmdAttr))
                {
                    if (cmdAttr.Contains("$parent[Window]", StringComparison.Ordinal))
                    {
                        int lastDot = cmdAttr.LastIndexOf('.');
                        int endBrace = cmdAttr.IndexOfAny(['}', ',', ' '], Math.Max(0, lastDot));
                        string propName = lastDot > 0 ? cmdAttr[(lastDot + 1)..(endBrace > lastDot ? endBrace : cmdAttr.Length)].Trim() : "";
                        var prop = vmType.GetProperty(propName);
                        Assert.NotNull(prop);
                    }
                    else
                    {
                        var m = bindingRx.Match(cmdAttr);
                        Assert.True(m.Success, $"Button '{name}' Command binding invalid: {cmdAttr}");
                        var prop = vmType.GetProperty(m.Groups[1].Value);
                        Assert.NotNull(prop);
                    }
                }
                if (!string.IsNullOrWhiteSpace(clickAttr))
                {
                    var meth = winType.GetMethod(clickAttr, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    Assert.NotNull(meth);
                }
                _output.WriteLine($"  [OK] Button {name} -> {cmdAttr ?? clickAttr ?? "<Button.Flyout>"}");
            }

            // 2. Every NumericUpDown.Value MUST bind to decimal or decimal? (Avalonia 11 requirement!)
            if (tag == "NumericUpDown")
            {
                string? valAttr = el.Attribute("Value")?.Value;
                Assert.False(string.IsNullOrWhiteSpace(valAttr), $"NumericUpDown '{name}' has no Value binding!");
                var m = bindingRx.Match(valAttr!);
                Assert.True(m.Success, $"NumericUpDown '{name}' invalid Value binding: {valAttr}");
                var prop = vmType.GetProperty(m.Groups[1].Value);
                Assert.NotNull(prop);
                Assert.True(prop!.PropertyType == typeof(decimal?) || prop.PropertyType == typeof(decimal),
                    $"NumericUpDown '{name}' binds to '{prop.Name}' of type {prop.PropertyType.Name}, MUST be decimal? for Avalonia 11!");
                _output.WriteLine($"  [OK] NumericUpDown {name} -> {prop.Name} ({prop.PropertyType.Name})");
            }

            // 3. Every CheckBox / ToggleSwitch IsChecked must bind to bool
            if (tag is "CheckBox" or "ToggleSwitch")
            {
                string? chkAttr = el.Attribute("IsChecked")?.Value;
                Assert.False(string.IsNullOrWhiteSpace(chkAttr), $"{tag} '{name}' has no IsChecked binding!");
                var m = bindingRx.Match(chkAttr!);
                Assert.True(m.Success);
                var prop = vmType.GetProperty(m.Groups[1].Value);
                Assert.NotNull(prop);
                Assert.Equal(typeof(bool), prop!.PropertyType);
                _output.WriteLine($"  [OK] {tag} {name} -> {prop.Name} (bool)");
            }

            // 4. Every ComboBox must have valid ItemsSource & SelectedItem on MainViewModel
            if (tag == "ComboBox")
            {
                foreach (var attrName in new[] { "ItemsSource", "SelectedItem" })
                {
                    string? v = el.Attribute(attrName)?.Value;
                    Assert.False(string.IsNullOrWhiteSpace(v), $"ComboBox '{name}' missing {attrName}!");
                    var m = bindingRx.Match(v!);
                    Assert.True(m.Success);
                    Assert.NotNull(vmType.GetProperty(m.Groups[1].Value));
                }
                _output.WriteLine($"  [OK] ComboBox {name}");
            }

            // 5. Every TextBox / AutoCompleteBox must have valid Text (and ItemsSource for AutoCompleteBox) on MainViewModel
            if (tag is "TextBox" or "AutoCompleteBox")
            {
                string? v = el.Attribute("Text")?.Value;
                Assert.False(string.IsNullOrWhiteSpace(v), $"{tag} '{name}' missing Text binding!");
                var m = bindingRx.Match(v!);
                Assert.True(m.Success);
                Assert.NotNull(vmType.GetProperty(m.Groups[1].Value));

                if (tag == "AutoCompleteBox")
                {
                    string? src = el.Attribute("ItemsSource")?.Value;
                    Assert.False(string.IsNullOrWhiteSpace(src), $"AutoCompleteBox '{name}' missing ItemsSource!");
                    var ms = bindingRx.Match(src!);
                    Assert.True(ms.Success);
                    Assert.NotNull(vmType.GetProperty(ms.Groups[1].Value));
                }
                _output.WriteLine($"  [OK] {tag} {name} -> {m.Groups[1].Value}");
            }

            // 6. Every DataGrid must have a valid ItemsSource (and SelectedItem if present)
            if (tag == "DataGrid")
            {
                string? src = el.Attribute("ItemsSource")?.Value;
                Assert.False(string.IsNullOrWhiteSpace(src), $"DataGrid '{name}' missing ItemsSource!");
                var m = bindingRx.Match(src!);
                Assert.True(m.Success);
                Assert.NotNull(vmType.GetProperty(m.Groups[1].Value));

                string? sel = el.Attribute("SelectedItem")?.Value;
                if (!string.IsNullOrWhiteSpace(sel))
                {
                    var ms = bindingRx.Match(sel);
                    Assert.True(ms.Success);
                    Assert.NotNull(vmType.GetProperty(ms.Groups[1].Value));
                }
                _output.WriteLine($"  [OK] DataGrid {name} -> {m.Groups[1].Value}");
            }
        }

        _output.WriteLine($"Total GUI interactables audited and verified: {auditedCount}");
        Assert.True(auditedCount >= 20, $"Expected >= 20 GUI interactables audited, got {auditedCount}");

        // Confirm unified 2-tab layout: Drafter (Finder + Planner + Optimizer) and Config & Prices
        var tabHeaders = doc.Descendants()
            .Where(e => e.Name.LocalName == "TabItem")
            .Select(e => e.Attribute("Header")?.Value ?? "")
            .ToList();
        int tabCount = tabHeaders.Count;
        Assert.Equal(2, tabCount);
        Assert.Contains("Drafter", tabHeaders);
        Assert.Contains("Config & Prices", tabHeaders);

        // Confirm Accuracy / Clear / eHP toolbar toggles were removed (always-on smart defaults in the base optimizer)
        var toggleNames = doc.Descendants()
            .Where(e => e.Name.LocalName == "ToggleSwitch")
            .Select(e => e.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value)
            .ToHashSet();
        Assert.DoesNotContain("BuildAccuracyToggle", toggleNames);
        Assert.DoesNotContain("BuildClearToggle", toggleNames);
        Assert.DoesNotContain("BuildEhpToggle", toggleNames);

        // 7. Enforce ThemeDictionaries best practice: zero hardcoded hex colors in MainWindow.axaml!
        string rawXaml = File.ReadAllText(LocateMainWindowXaml());
        var hexMatch = Regex.Match(rawXaml, @"=""#[0-9A-Fa-f]{6,8}""");
        Assert.False(hexMatch.Success, $"MainWindow.axaml contains hardcoded hex color '{hexMatch.Value}' — use DynamicResource theme brushes!");

        // 8. Enforce responsive design best practices: native DPI (no LayoutTransformControl zoom clutter),
        // GridSplitters, readable NumericUpDown widths, and full-cell tooltips on every DataGridTemplateColumn!
        Assert.DoesNotContain(doc.Descendants(), e => e.Name.LocalName == "LayoutTransformControl");
        Assert.DoesNotContain(doc.Descendants(), e => e.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value == "ZoomComboBox");
        int splitters = doc.Descendants().Count(e => e.Name.LocalName == "GridSplitter");
        Assert.True(splitters >= 4, $"Expected >= 4 GridSplitters for resizable panes, got {splitters}");

        foreach (var tmplCol in doc.Descendants().Where(e => e.Name.LocalName == "DataGridTemplateColumn"))
        {
            var borderCell = tmplCol.Descendants().FirstOrDefault(d => d.Name.LocalName == "Border" && d.Attribute("ToolTip.Tip") is not null);
            Assert.NotNull(borderCell);
        }

        foreach (var num in doc.Descendants().Where(e => e.Name.LocalName == "NumericUpDown"))
        {
            string nName = num.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value ?? "(unnamed)";
            if (double.TryParse(num.Attribute("Width")?.Value, out double w))
                Assert.True(w >= 112, $"NumericUpDown '{nName}' width {w} is too narrow and will clip digits!");
            Assert.Equal("False", num.Attribute("ClipValueToMinMax")?.Value);
        }

        // 9. Enforce concise gamer-friendly ToolTip.Tip (3-9 words) on every control AND every DataGrid column header!
        var tooltipTargets = new HashSet<string> { "Button", "CheckBox", "ToggleSwitch", "ComboBox", "NumericUpDown", "TextBox", "AutoCompleteBox" };
        int tooltipCount = 0;
        foreach (var el in doc.Descendants().Where(e => tooltipTargets.Contains(e.Name.LocalName)))
        {
            string name = el.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value ?? el.Name.LocalName;
            string? tip = el.Attribute("ToolTip.Tip")?.Value;
            Assert.False(string.IsNullOrWhiteSpace(tip), $"Control '{name}' is missing ToolTip.Tip!");
            int words = tip!.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            Assert.InRange(words, 3, 9);
            tooltipCount++;
        }

        foreach (var col in doc.Descendants().Where(e => e.Name.LocalName is "DataGridTextColumn" or "DataGridCheckBoxColumn" or "DataGridTemplateColumn"))
        {
            var headerEl = col.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith(".Header"));
            Assert.NotNull(headerEl);
            // CRITICAL Avalonia 11 invariant: NEVER place a Visual (e.g. TextBlock) directly inside DataGrid*.Header!
            // Sharing a Visual instance crashes Avalonia on column drag/reorder/re-layout ("already has a visual parent").
            Assert.DoesNotContain(headerEl!.Descendants(), d => d.Name.LocalName == "TextBlock");

            var headerInfo = headerEl.Elements().FirstOrDefault(d => d.Name.LocalName == "ColumnHeaderInfo");
            Assert.NotNull(headerInfo);
            string headerName = headerInfo!.Attribute("Text")?.Value ?? "(unnamed)";

            string? wAttr = col.Attribute("Width")?.Value;
            Assert.True(wAttr == "Auto" || wAttr == "*", $"DataGrid column '{headerName}' should use Auto or * width, got '{wAttr}'");
            Assert.True(double.TryParse(col.Attribute("MinWidth")?.Value, out double mw) && mw >= 60,
                $"DataGrid column '{headerName}' should have MinWidth >= 60 to prevent header truncation!");

            string? colTip = headerInfo.Attribute("Tip")?.Value;
            Assert.False(string.IsNullOrWhiteSpace(colTip), $"DataGrid column '{headerName}' header is missing Tip!");
            int words = colTip!.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            Assert.InRange(words, 3, 9);
            tooltipCount++;
        }

        // 10. Copy-hygiene & anti-AI-slop guard: zero internal solver jargon, exclamation hype, or OS bitmap emojis
        // in player-facing XAML attributes!
        string[] bannedUiSubstrings = ["perturbation", "learned residuals", "producer-consumer", "Pareto", "🔒", "🔓", "▶", "★", "⚠", "!"];
        var emAcronymRx = new Regex(@"\bEM\b", RegexOptions.Compiled);
        string[] userTextAttrs = ["Text", "Content", "ToolTip.Tip", "Tip", "Watermark", "Header"];
        foreach (var el in doc.Descendants())
        {
            foreach (var attrName in userTextAttrs)
            {
                string? val = el.Attribute(attrName)?.Value;
                if (string.IsNullOrWhiteSpace(val) || val.StartsWith("{Binding", StringComparison.Ordinal))
                    continue;
                Assert.False(emAcronymRx.IsMatch(val),
                    $"MainWindow.axaml {el.Name.LocalName}.{attrName}=\"{val}\" leaks internal 'EM' solver jargon!");
                foreach (var banned in bannedUiSubstrings)
                {
                    Assert.False(val.Contains(banned, StringComparison.OrdinalIgnoreCase),
                        $"MainWindow.axaml {el.Name.LocalName}.{attrName}=\"{val}\" contains banned UI jargon/emoji/hype '{banned}'!");
                }
            }
        }
        _output.WriteLine($"Responsive, Theme, Copy-Hygiene & Tooltip audit passed: 0 hardcoded colors, 0 jargon/emoji leaks, {splitters} GridSplitters, {tabCount} tabs, {tooltipCount} concise tooltips verified.");
    }

    [Fact]
    public void AuditMainViewModel_CommandStatesFiltersAndNumericKnobsWork()
    {
        string tmpDb = Path.Combine(Path.GetTempPath(), $"poe_gui_audit_{Guid.NewGuid():N}.db");
        try
        {
            using var vm = new MainViewModel(tmpDb);

            // Initially busy and engine not ready: action commands must be disabled
            Assert.False(vm.RefreshEconomyCommand.CanExecute(null));
            Assert.False(vm.UnifiedOptimizeCommand.CanExecute(null));
            Assert.False(vm.RunOptimizationCommand.CanExecute(null));
            Assert.False(vm.LoadSelectedSnapshotCommand.CanExecute(null));
            Assert.True(vm.CancelOperationCommand.CanExecute(null));

            // Simulate engine ready & idle
            vm.IsEngineReady = true;
            vm.IsBusy = false;
            Assert.True(vm.RefreshEconomyCommand.CanExecute(null));
            Assert.True(vm.UnifiedOptimizeCommand.CanExecute(null));
            Assert.True(vm.RunOptimizationCommand.CanExecute(null));
            Assert.False(vm.CancelOperationCommand.CanExecute(null));

            // Verify unified 1-workspace adaptive states (Global Frontier -> Guided Plan -> Imported Refinement)
            Assert.True(vm.IsFrontierView);
            Assert.True(vm.ShowQuickArchetypeStarters);
            Assert.False(vm.ShowPlanChipTray);
            Assert.False(vm.ShowOptimizerChipTray);
            Assert.Equal("Draft Builds", vm.UnifiedOptimizeButtonText);

            vm.AddChipToWorkbench(new ArchetypeChip(
                ArchetypeChipKind.Keystone,
                "Chaos Inoculation",
                "Chaos Inoculation"));
            Assert.False(vm.ShowQuickArchetypeStarters);
            Assert.True(vm.ShowPlanChipTray);
            Assert.Equal("Draft Plan", vm.UnifiedOptimizeButtonText);

            vm.ClearWorkbenchSeedCommand.Execute(null);
            Assert.True(vm.ShowQuickArchetypeStarters);
            Assert.Equal("Draft Builds", vm.UnifiedOptimizeButtonText);

            // Verify LoadSnapshot enables only when a snapshot is selected
            vm.SelectedSnapshotSummary = new SnapshotSummary { Id = 1, League = "Covens", DivineChaosRate = 150, TotalItems = 1000 };
            Assert.True(vm.LoadSelectedSnapshotCommand.CanExecute(null));

            // Verify sensible defaults (MaxUniqueSlots == 2, All-Rounder default goal, Build Accuracy/Clear/eHP & Factor Graph ON)
            Assert.Equal(2m, vm.MaxUniqueSlots);
            Assert.True(vm.BuildAccuracy);
            Assert.True(vm.BuildClear);
            Assert.True(vm.BuildEhp);
            Assert.True(vm.EnableFactorGraphCombos);
            Assert.Equal(FrontierAxisMode.AllRounder, vm.ActiveFrontierAxisMode);

            // Verify all NumericUpDown decimal? knobs flow cleanly into OptimizerSettings
            vm.MaxSkillsToEvaluate = 42m;
            vm.MaxUniqueSlots = 7m;
            vm.BaselineIncDamagePct = 325m;
            vm.BaselineIncSpeedPct = 60m;
            vm.BaselineIncCritPct = 275m;
            vm.BaselineCritMultiPct = 150m;
            vm.SlotTaxPct = 8.5m;
            vm.ResistTaxPerPct = 0.50m;
            Assert.False(vm.UseMaxBudget); // Default OFF!
            vm.UseMaxBudget = true;
            vm.MaxBudgetChaos = 1200m;
            vm.ExcludeAwakenedGems = true;
            vm.ExcludeExceptionalGems = true;
            vm.RequireLivePrices = true;
            vm.HideScarceItems = false;

            var s = vm.BuildOptimizerSettings();
            Assert.Equal(42, s.MaxSkillsToEvaluate);
            Assert.Equal(7, s.MaxUniqueSlots);
            Assert.Equal(325, s.Baseline.BaselineIncDamagePct);
            Assert.Equal(60, s.Baseline.BaselineIncSpeedPct);
            Assert.Equal(275, s.Baseline.BaselineIncCritPct);
            Assert.Equal(150, s.Baseline.BaselineCritMultiPct);
            Assert.Equal(8.5, s.RareSlotOpportunityTaxPct);
            Assert.Equal(0.50, s.UncappedResistTaxPerPct);
            Assert.True(s.UseMaxBudget);
            Assert.Equal(1200.0, s.MaxBudgetChaos);
            Assert.False(s.HideScarceItems);
            vm.HideScarceItems = true;
            vm.UseMaxBudget = false;

            // Verify live filtering (ParetoOnly, ChartAxisMode, SkillFilterText, SelectedArchetype, SelectedBuildSlots)
            int chartRefreshes = 0;
            bool lastResetLimits = false;
            vm.ChartNeedsRefresh += reset => { chartRefreshes++; lastResetLimits = reset; };

            vm.LoadBuildsForTest(
            [
                new EvaluatedBuild
                {
                    // Cheapest (40c), strong DPS (120k), solid EHP (30k), high Clear/Ease -> ON All-Rounder, Chill Mapper & Boss Rusher frontiers!
                    SkillName = "Cyclone", Archetype = "Attack (Melee)", TotalCostChaos = 40, EffectiveDps = 120_000, EffectiveHealthPool = 30_000, ScalingMultPer10x = 1.60, ClearScore = 76, EaseScore = 88, IsFeasible = true,
                    UniquesSummary = "Hrimsorrow", SupportsSummary = "Shockwave",
                    Slots = [new SlotChoice { Slot = "Gloves", Name = "Hrimsorrow", ChaosPrice = 2, MarginalDpsGainPct = 15, MarginalEhpGainPct = -4, ListingCount = 180 }]
                },
                new EvaluatedBuild
                {
                    // Stationary low-clear boss cannon (200c, 180k DPS, Clear 28, Ease 36) -> Dominated on All-Rounder/Chill Mapper, wins on Boss Rusher!
                    SkillName = "Lightning Tendrils", Archetype = "Spell", TotalCostChaos = 200, EffectiveDps = 180_000, EffectiveHealthPool = 22_000, ScalingMultPer10x = 1.40, ClearScore = 28, EaseScore = 36, IsFeasible = true,
                    UniquesSummary = "Pledge of Hands", SupportsSummary = "Infused Channelling"
                },
                new EvaluatedBuild
                {
                    // Highest DPS (300k), highest EHP (45k), high Clear (78) at 500c -> ON ALL frontiers!
                    SkillName = "Ice Nova", Archetype = "Spell", TotalCostChaos = 500, EffectiveDps = 300_000, EffectiveHealthPool = 45_000, ScalingMultPer10x = 3.00, ClearScore = 78, EaseScore = 74, IsFeasible = true,
                    UniquesSummary = "Ralakesh's Impatience", SupportsSummary = "Spell Echo"
                },
                new EvaluatedBuild
                {
                    // High clear/ease projectile mapper (100c, 120k DPS, Clear 88, Ease 86) -> beats Cyclone on Chill Mapper & Pareto under Attack (Proj)!
                    SkillName = "Lightning Arrow", Archetype = "Attack (Proj)", TotalCostChaos = 100, EffectiveDps = 120_000, EffectiveHealthPool = 25_000, ScalingMultPer10x = 1.70, ClearScore = 88, EaseScore = 86, IsFeasible = true,
                    UniquesSummary = "Hyrri's Ire", SupportsSummary = "Trinity"
                }
            ]);

            Assert.Equal(4, vm.FilteredBuilds.Count);
            Assert.True(chartRefreshes > 0);
            Assert.True(lastResetLimits); // Loading new builds resets chart bounds
            Assert.NotNull(vm.SelectedBuild);
            // Selecting another build MUST preserve the current chart viewport (resetLimits == false)
            vm.SelectedBuild = vm.FilteredBuilds.Last();
            Assert.False(lastResetLimits);

            // Default mode = All-Rounder: stationary low-clear Lightning Tendrils is DOMINATED and pushed off the frontier!
            Assert.Equal(FrontierAxisMode.AllRounder, vm.ActiveFrontierAxisMode);
            vm.ParetoOnly = true;
            Assert.DoesNotContain(vm.FilteredBuilds, b => b.SkillName == "Lightning Tendrils");
            Assert.Contains(vm.FilteredBuilds, b => b.SkillName == "Cyclone");
            Assert.Contains(vm.FilteredBuilds, b => b.SkillName == "Ice Nova");

            // Switching to Chill Mapper: Cyclone (40c) & Lightning Arrow (100c, Clear 88) lead the mapper frontier!
            vm.SelectedChartAxisMode = "Chill Mapper";
            Assert.Equal(FrontierAxisMode.ChillMapper, vm.ActiveFrontierAxisMode);
            Assert.Contains(vm.FilteredBuilds, b => b.SkillName == "Lightning Arrow");
            Assert.DoesNotContain(vm.FilteredBuilds, b => b.SkillName == "Lightning Tendrils");

            // Switching to Boss Rusher (pure DPS vs Cost): Lightning Tendrils (200c, 180k) legitimately re-enters the boss frontier!
            vm.SelectedChartAxisMode = "Boss Rusher";
            Assert.Equal(FrontierAxisMode.DpsVsCost, vm.ActiveFrontierAxisMode);
            Assert.Contains(vm.FilteredBuilds, b => b.SkillName == "Lightning Tendrils");
            Assert.DoesNotContain(vm.FilteredBuilds, b => b.SkillName == "Lightning Arrow");

            // Switching to Tanky (DPS vs EHP): Ice Nova (45k EHP, 300k DPS) dominates all others!
            vm.SelectedChartAxisMode = "Tanky";
            Assert.Equal(FrontierAxisMode.DpsVsEhp, vm.ActiveFrontierAxisMode);
            Assert.Single(vm.FilteredBuilds);
            Assert.Equal("Ice Nova", vm.FilteredBuilds[0].SkillName);

            // Switching to Scaling: Cyclone & Ice Nova are the 2 Dual Pareto winners!
            vm.SelectedChartAxisMode = "Scaling";
            Assert.Equal(FrontierAxisMode.ScalingVsDpsPerChaos, vm.ActiveFrontierAxisMode);
            Assert.Equal(2, vm.FilteredBuilds.Count);
            vm.SelectedChartAxisMode = "All-Rounder";

            // Switching Archetype to Attack (Proj) MUST dynamically recompute the frontier for Attack (Proj)!
            vm.SelectedArchetype = "Attack (Proj)";
            Assert.Single(vm.FilteredBuilds);
            Assert.Equal("Lightning Arrow", vm.FilteredBuilds[0].SkillName);
            Assert.True(vm.FilteredBuilds[0].IsParetoOptimal);

            // Spell slice under All-Rounder: both Lightning Tendrils (cheaper 200c) and Ice Nova (higher score 500c) sit on the Spell frontier
            vm.SelectedArchetype = "Spell";
            Assert.Equal(2, vm.FilteredBuilds.Count);
            Assert.Equal("Ice Nova", vm.FilteredBuilds[0].SkillName);
            Assert.Equal("Lightning Tendrils", vm.FilteredBuilds[1].SkillName);

            // Reset & test debounced text filter + autocomplete suggestions + immediate commit + clear
            vm.ParetoOnly = false;
            vm.SelectedArchetype = "All";
            Assert.Contains("Cyclone", vm.SkillFilterSuggestions);
            Assert.Contains("Hrimsorrow", vm.SkillFilterSuggestions);

            // Typing mid-word should NOT synchronously thrash FilteredBuilds (250ms debounce active!)
            vm.SkillFilterText = "Hrimsorrow";
            Assert.True(vm.HasSkillFilter);
            Assert.Equal(4, vm.FilteredBuilds.Count); // Still waiting for user to finish typing!

            // Pressing Enter / picking autocomplete commits immediately
            vm.CommitSkillFilterNow();
            Assert.Single(vm.FilteredBuilds);
            Assert.Equal("Cyclone", vm.FilteredBuilds[0].SkillName);
            Assert.Single(vm.SelectedBuildSlots);

            // Clicking Clear (or Escape) clears and restores immediately with zero debounce delay
            vm.ClearSkillFilterCommand.Execute(null);
            Assert.False(vm.HasSkillFilter);
            Assert.Equal(4, vm.FilteredBuilds.Count);

            // Verify Light / Dark mode toggle
            bool initialDark = vm.IsDarkTheme;
            bool? themeEventVal = null;
            vm.ThemeChanged += d => themeEventVal = d;
            vm.ToggleThemeCommand.Execute(null);
            Assert.Equal(!initialDark, vm.IsDarkTheme);
            Assert.Equal(!initialDark, themeEventVal);
            Assert.Equal(vm.IsDarkTheme ? "Light Mode" : "Dark Mode", vm.ThemeToggleLabel);
            // Toggle back so user prefs aren't polluted by unit test
            vm.ToggleThemeCommand.Execute(null);

            // Verify startup persistence: saving economy + last builds restores IMMEDIATELY in a brand-new MainViewModel!
            var econRepo = new PoESlotOptimizer.Core.Economy.EconomyRepository(tmpDb);
            econRepo.SaveSnapshot(new EconomySnapshot
            {
                League = "Covens",
                FetchedAtUtc = DateTime.UtcNow,
                DivineChaosRate = 142.0,
                TotalItems = 1,
                UniquePrices = new Dictionary<string, PriceEntry>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Hrimsorrow"] = new PriceEntry { Name = "Hrimsorrow", Category = "UniqueArmour", ChaosValue = 2, DivineValue = 0.014, ListingCount = 200 }
                }
            });
            vm.LoadBuildsForTest(
            [
                new EvaluatedBuild { SkillName = "Cyclone", Archetype = "Attack (Melee)", TotalCostChaos = 40, EffectiveDps = 120_000, ScalingMultPer10x = 2.1 }
            ], persist: true);

            using var vmReloaded = new MainViewModel(tmpDb);
            Assert.True(vmReloaded.HasLiveEconomy);
            Assert.Equal("Covens", vmReloaded.SelectedLeague);
            Assert.Contains("142c", vmReloaded.DivineRateText);
            Assert.Single(vmReloaded.FilteredBuilds);
            Assert.Equal("Cyclone", vmReloaded.FilteredBuilds[0].SkillName);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(tmpDb)) File.Delete(tmpDb);
            if (File.Exists(tmpDb + ".evalcache.db")) File.Delete(tmpDb + ".evalcache.db");
        }
    }

    [Fact]
    public void ViewB_LiveGhostPreview_StructuredDiffs_FilterPills_And_ShoppingList_Work()
    {
        string tmpDb = Path.Combine(Path.GetTempPath(), $"poe_viewb_diff_{Guid.NewGuid():N}.db");
        try
        {
            using var vm = new MainViewModel(tmpDb);

            var character = new ImportedCharacterInfo
            {
                Level = 94,
                ClassName = "Ranger",
                AscendancyName = "Deadeye",
                AllocatedNodes = 114,
                AllocatedNodeIds = [101, 102, 103, 104],
                MasterySelections = new Dictionary<int, int> { [500] = 5001 },
                AnointNotable = "Charisma",
                MainSkillName = "Lightning Arrow",
                MainSkillSlot = "Body Armour",
                MainSupportNames = ["Trinity", "Elemental Damage with Attacks", "Inspiration", "Mirage Archer", "Returning Projectiles"],
                EquippedItems =
                [
                    new ImportedItemEntry { Slot = "Gloves", Name = "Viper Grip", BaseType = "Slink Gloves", Rarity = "RARE" },
                    new ImportedItemEntry { Slot = "Belt", Name = "Gale Buckle", BaseType = "Stygian Vise", Rarity = "RARE" }
                ]
            };

            var baseline = new PoBEvalResult
            {
                Success = true,
                CombinedDps = 2_400_000,
                EffectiveHealthPool = 42_000,
                PhysMaxHit = 11_200,
                EleMaxHit = 31_000,
                FireResist = 75,
                ColdResist = 75,
                LightningResist = 75,
                ChaosResist = 12,
                ManaUnreserved = 110,
                ManaCost = 22
            };

            var gearSwap = new BuildPerturbation
            {
                Id = "gear:Gloves:Shadows and Dust",
                Kind = PerturbationKind.UniqueSwap,
                ColorKind = ArchetypeChipKind.Unique,
                CategoryBadge = "Gear Swap",
                ConflictGroup = "Slot:Gloves",
                Title = "Gloves → Shadows and Dust",
                DeltaDpsPct = 14.5,
                DeltaEhpPct = -4.2,
                NewDps = 2_748_000,
                NewEhp = 40_236,
                ChaosCost = 45,
                IsParetoOptimal = true,
                NeedsRebalance = true,
                FeasibilityNote = "⚠ Rebalance: Res 68%",
                OverrideUniqueNameBySlot = new Dictionary<string, string> { ["Gloves"] = "Shadows and Dust" },
                PreviewEval = new PoBEvalResult
                {
                    Success = true,
                    CombinedDps = 2_748_000,
                    EffectiveHealthPool = 40_236,
                    PhysMaxHit = 10_800,
                    EleMaxHit = 26_500,
                    FireResist = 68,
                    ColdResist = 75,
                    LightningResist = 75,
                    ChaosResist = 12,
                    ManaUnreserved = 110,
                    ManaCost = 22
                }
            };

            var gemSwap = new BuildPerturbation
            {
                Id = "gem:Awakened Elemental Damage with Attacks",
                Kind = PerturbationKind.AwakenedGem,
                ColorKind = ArchetypeChipKind.Skill,
                CategoryBadge = "Awakened Gem",
                ConflictGroup = "Support:1",
                Title = "Elemental Damage with Attacks → Awakened Elemental Damage with Attacks",
                DeltaDpsPct = 9.2,
                DeltaEhpPct = 0.0,
                NewDps = 2_620_800,
                NewEhp = 42_000,
                ChaosCost = 320,
                DivineCost = 2.1,
                IsParetoOptimal = true,
                NewSupportNames = ["Trinity", "Awakened Elemental Damage with Attacks", "Inspiration", "Mirage Archer", "Returning Projectiles"],
                PreviewEval = new PoBEvalResult
                {
                    Success = true,
                    CombinedDps = 2_620_800,
                    EffectiveHealthPool = 42_000,
                    PhysMaxHit = 11_200,
                    EleMaxHit = 31_000,
                    FireResist = 75,
                    ColdResist = 75,
                    LightningResist = 75,
                    ChaosResist = 12,
                    ManaUnreserved = 110,
                    ManaCost = 24
                }
            };

            var jointPkg = new BuildPerturbation
            {
                Id = "em:bundle:converged",
                Kind = PerturbationKind.JointPackage,
                ColorKind = ArchetypeChipKind.ScalingAxis,
                CategoryBadge = "EM Joint Package",
                ConflictGroup = "Package:Joint",
                Title = "EM Converged Package (3 steps)",
                DeltaDpsPct = 28.4,
                DeltaEhpPct = 6.5,
                NewDps = 3_081_600,
                NewEhp = 44_730,
                ChaosCost = 410,
                DivineCost = 2.7,
                RegretCost = 2,
                IsParetoOptimal = true,
                OverrideUniqueNameBySlot = new Dictionary<string, string> { ["Belt"] = "Perseverance" },
                NewAnointNotable = "Heartseeker",
                NewTreeNodeIds = [101, 102, 201, 202],
                NewMasterySelections = new Dictionary<int, int> { [500] = 5002 },
                AddedSecondaryGroups = [new SecondarySkillGroupRequest { SkillGemName = "Sniper's Mark", SupportGemNames = ["Mark On Hit"], Slot = "Boots" }],
                PreviewEval = new PoBEvalResult
                {
                    Success = true,
                    CombinedDps = 3_081_600,
                    EffectiveHealthPool = 44_730,
                    PhysMaxHit = 12_900,
                    EleMaxHit = 33_400,
                    FireResist = 75,
                    ColdResist = 75,
                    LightningResist = 75,
                    ChaosResist = 12,
                    ManaUnreserved = 95,
                    ManaCost = 22
                }
            };

            vm.LoadOptimizerPreviewForTest(character, baseline, [gearSwap, gemSwap, jointPkg]);

            // 1. Instant 0ms Ghost Preview activates on the initially selected first row (gearSwap)
            Assert.Equal("Previewing", vm.OptDiffModeBadge);
            Assert.Equal("Preview", vm.OptDiffModeTag);
            Assert.Equal("Pos", vm.OptDpsDeltaTag);
            Assert.Equal("Warn", vm.OptMinResTag);
            Assert.Contains("75% → 68%", vm.OptMinResText);
            Assert.True(vm.HasActiveDiffs);
            Assert.Single(vm.ActiveCharacterDiffs);
            Assert.Equal("GEAR", vm.ActiveCharacterDiffs[0].BadgeText);
            Assert.Contains("Viper Grip", vm.ActiveCharacterDiffs[0].OldText);
            Assert.Equal("Shadows and Dust", vm.ActiveCharacterDiffs[0].NewText);
            Assert.True(gearSwap.DpsBarWidth > 0);

            // 2. Filter pills work and immediately re-sync selection & diff inspector
            vm.SetOptFilterModeCommand.Execute("Gems");
            Assert.True(vm.IsOptFilterGems);
            Assert.Single(vm.FilteredOptimizerSuggestions);
            Assert.Equal(gemSwap, vm.SelectedOptimizerSuggestion);
            Assert.Single(vm.ActiveCharacterDiffs);
            Assert.Equal("GEM", vm.ActiveCharacterDiffs[0].BadgeText);
            Assert.Equal("Elemental Damage with Attacks", vm.ActiveCharacterDiffs[0].OldText);
            Assert.Equal("Awakened Elemental Damage with Attacks", vm.ActiveCharacterDiffs[0].NewText);

            vm.SetOptFilterModeCommand.Execute("Joint");
            Assert.True(vm.IsOptFilterJoint);
            Assert.Single(vm.FilteredOptimizerSuggestions);
            Assert.Equal(jointPkg, vm.SelectedOptimizerSuggestion);
            // Joint package emits Gear + Anoint + Utility + Tree + Mastery = 5 structured diff cards!
            Assert.Equal(5, vm.ActiveCharacterDiffs.Count);
            Assert.Contains(vm.ActiveCharacterDiffs, d => d.BadgeText == "GEAR" && d.NewText == "Perseverance");
            Assert.Contains(vm.ActiveCharacterDiffs, d => d.BadgeText == "ANOINT" && d.OldText == "Charisma" && d.NewText == "Heartseeker");
            Assert.Contains(vm.ActiveCharacterDiffs, d => d.BadgeText == "UTILITY" && d.NewText.Contains("Sniper's Mark"));
            Assert.Contains(vm.ActiveCharacterDiffs, d => d.BadgeText == "TREE" && d.SlotLabel.Contains("−2 / +2"));
            Assert.Contains(vm.ActiveCharacterDiffs, d => d.BadgeText == "MASTERY");
            Assert.Equal("Pos", vm.OptMaxHitDeltaTag);

            // 3. Human-readable passive node & mastery resolver produces real PoE names
            var namedDiffs = PoESlotOptimizer.Core.Engine.BuildOptimizerEngine.BuildCharacterDiffItems(
                character,
                [jointPkg],
                nodeResolver: id => id switch
                {
                    103 => ("Acuity", true),
                    104 => ("Dexterity", false),
                    201 => ("Fangs of the Viper", true),
                    202 => ("Dexterity", false),
                    _ => ($"Node #{id}", false)
                },
                masteryResolver: eff => eff == 5001
                    ? ("Life Mastery", "+50 to maximum Life")
                    : ("Life Mastery", "15% increased maximum Life if there are no Life Modifiers on Equipped Body Armour"));
            var treeCard = namedDiffs.Single(d => d.BadgeText == "TREE");
            Assert.Contains("Acuity", treeCard.OldText);
            Assert.Contains("+1 small", treeCard.OldText);
            Assert.Contains("Fangs of the Viper", treeCard.NewText);
            var masteryCard = namedDiffs.Single(d => d.BadgeText == "MASTERY");
            Assert.Equal("Life Mastery", masteryCard.SlotLabel);
            Assert.Contains("15% increased maximum Life", masteryCard.NewText);

            // 4. Plain-text shopping & respec checklist formats cleanly
            string? checklist = vm.BuildActiveShoppingChecklistText();
            Assert.False(string.IsNullOrWhiteSpace(checklist));
            Assert.Contains("PoE Drafter Upgrade Checklist", checklist!);
            Assert.Contains("Perseverance", checklist);
            Assert.Contains("Heartseeker", checklist);
            Assert.Contains("Orbs of Regret: 2", checklist);

            // Reset filter back to All
            vm.SetOptFilterModeCommand.Execute("All");
            Assert.Equal(3, vm.FilteredOptimizerSuggestions.Count);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(tmpDb)) File.Delete(tmpDb);
            if (File.Exists(tmpDb + ".evalcache.db")) File.Delete(tmpDb + ".evalcache.db");
        }
    }

    [Fact]
    public void ViewB_UnlockGems_IncludesMainActiveSkill_AndScreensWeaponCompatibleAndTransfiguredSkills()
    {
        var bowChar = new ImportedCharacterInfo
        {
            Level = 92,
            ClassName = "Ranger",
            AscendancyName = "Deadeye",
            MainSkillName = "Lightning Arrow",
            MainSkillSlot = "Body Armour",
            WeaponBaseCategory = "Bow",
            UseTwoHandBaseline = true,
            MainSupportNames = ["Trinity", "Returning Projectiles", "Inspiration"]
        };

        // 1. Toggle chips include the Main Active Skill chip right alongside Support chips
        var chips = PoESlotOptimizer.Core.Engine.BuildOptimizerEngine.BuildToggleChipsForCharacter(bowChar);
        var activeChip = chips.Single(c => c.Category == OptimizerChipCategory.ActiveSkill);
        Assert.Equal("Lightning Arrow", activeChip.DisplayLabel);
        Assert.Equal("Main", activeChip.SubLabel);
        Assert.True(activeChip.IsLocked);

        // 2. Candidate selection prioritizes Transfigured variants and strictly respects Bow weapon restrictions
        var curSkill = new ActiveSkillInfo
        {
            Name = "Lightning Arrow",
            IsAttack = true,
            IsProjectile = true,
            Color = 2,
            AllowedWeaponTypes = ["Bow"],
            Tags = ["Attack", "Projectile", "Lightning", "Bow"]
        };
        var catalogSkills = new List<ActiveSkillInfo>
        {
            curSkill,
            new() { Name = "Lightning Arrow of Electrocution", IsAttack = true, IsProjectile = true, Color = 2, AllowedWeaponTypes = ["Bow"], Tags = ["Attack", "Projectile", "Lightning", "Bow"], ChaosPrice = 25 },
            new() { Name = "Storm Rain", IsAttack = true, IsProjectile = true, Color = 2, AllowedWeaponTypes = ["Bow"], Tags = ["Attack", "Projectile", "Lightning", "Bow"], ChaosPrice = 2 },
            new() { Name = "Heavy Strike", IsAttack = true, IsMelee = true, Color = 1, AllowedWeaponTypes = ["One Handed Sword", "Two Handed Axe"], Tags = ["Attack", "Melee", "Strike"], ChaosPrice = 1 },
            new() { Name = "Arc", IsSpell = true, Color = 3, Tags = ["Spell", "Lightning", "Chaining"], ChaosPrice = 1 },
            new() { Name = "Death Aura", IsSpell = true, IsDoT = true, GrantedByUniqueName = "Death's Oath", Tags = ["Spell", "Chaos", "AoE"] }
        };

        var candidates = PoESlotOptimizer.Core.Engine.BuildOptimizerEngine.SelectCompatibleActiveSkillCandidates(
            bowChar, curSkill, catalogSkills, maxBudgetChaos: 500.0);
        Assert.Equal(2, candidates.Count);
        Assert.Equal("Lightning Arrow of Electrocution", candidates[0].Name); // Transfigured variant ranked #1!
        Assert.Equal("Storm Rain", candidates[1].Name);
        Assert.DoesNotContain(candidates, s => s.Name == "Heavy Strike");
        Assert.DoesNotContain(candidates, s => s.Name == "Arc");
        Assert.DoesNotContain(candidates, s => s.Name == "Death Aura");

        // 3. ActiveSkillSwap + Support Re-Link emits BOTH [SKILL] and [GEM] diff cards and filters under "Gems"
        var skillRelink = new BuildPerturbation
        {
            Id = "skillrelink:Storm Rain",
            Kind = PerturbationKind.ActiveSkillSwap,
            ColorKind = ArchetypeChipKind.Skill,
            CategoryBadge = "Skill + Re-Link",
            ConflictGroup = "ActiveSkill",
            Title = "Storm Rain + 1g Re-Link",
            DeltaDpsPct = 18.5,
            NewDps = 3_100_000,
            ChaosCost = 14,
            NewActiveSkillName = "Storm Rain",
            NewSupportNames = ["Trinity", "Concentrated Effect", "Inspiration"]
        };
        Assert.Equal("Gems", skillRelink.FilterCategory);

        var diffs = PoESlotOptimizer.Core.Engine.BuildOptimizerEngine.BuildCharacterDiffItems(bowChar, [skillRelink]);
        Assert.Equal(2, diffs.Count);
        Assert.Equal("SKILL", diffs[0].BadgeText);
        Assert.Equal("Lightning Arrow", diffs[0].OldText);
        Assert.Equal("Storm Rain", diffs[0].NewText);
        Assert.Equal("GEM", diffs[1].BadgeText);
        Assert.Equal("Returning Projectiles", diffs[1].OldText);
        Assert.Equal("Concentrated Effect", diffs[1].NewText);
    }

    [Fact]
    public void CatalogSqliteCache_RoundTripsCleanly_AndPerformanceProfilePersists()
    {
        string tmpDb = Path.Combine(Path.GetTempPath(), $"poe_cat_cache_{Guid.NewGuid():N}.db");
        try
        {
            var repo = new PoESlotOptimizer.Core.Economy.EvalCacheRepository(tmpDb);
            Assert.Null(repo.TryLoadCatalog("key_v1"));

            var sample = new PoBCatalog
            {
                PoBVersion = "2.52.0 (3.30)",
                ActiveSkills = [new ActiveSkillInfo { Name = "Lightning Arrow", IsAttack = true, IsProjectile = true, AllowedWeaponTypes = ["Bow"] }],
                SupportGems = [new SupportGemInfo { Name = "Trinity", Color = 2 }],
                Uniques = [new UniqueItemInfo { Name = "Hrimsorrow", Slot = GearSlot.Gloves, BaseType = "Goathide Gloves" }],
                AllGemNames = ["Lightning Arrow", "Trinity"]
            };
            repo.SaveCatalog("key_v1", sample);

            var loaded = repo.TryLoadCatalog("key_v1");
            Assert.NotNull(loaded);
            Assert.Equal("2.52.0 (3.30)", loaded!.PoBVersion);
            Assert.Single(loaded.ActiveSkills);
            Assert.Equal("Lightning Arrow", loaded.ActiveSkills[0].Name);
            Assert.Single(loaded.Uniques);
            Assert.Null(repo.TryLoadCatalog("key_v2_stale"));

            // Verify Performance Profile updates hardware summary cleanly in MainViewModel
            var prefs = new PoESlotOptimizer.App.Services.UiPreferences { PerformanceProfile = "Auto" };
            using var vm = new MainViewModel(tmpDb, prefs);
            Assert.Equal("Auto (Recommended)", vm.SelectedPerformanceProfile);
            Assert.False(string.IsNullOrWhiteSpace(vm.HardwareSummaryText));
            vm.SelectedPerformanceProfile = "Quiet";
            Assert.Equal("Quiet", prefs.PerformanceProfile);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(tmpDb)) File.Delete(tmpDb);
            if (File.Exists(tmpDb + ".evalcache.db")) File.Delete(tmpDb + ".evalcache.db");
        }
    }

    [Fact]
    public void UpdateChecker_WindowBoundsClamping_AndPriceFreshness_BehaveCleanly()
    {
        // 1. SemVer comparison handles v-prefixes, equal versions, older versions, and prereleases
        Assert.True(PoESlotOptimizer.Core.Services.UpdateCheckerService.IsNewerVersion("0.36.0", "v0.37.0"));
        Assert.True(PoESlotOptimizer.Core.Services.UpdateCheckerService.IsNewerVersion("v0.36.0", "0.36.1"));
        Assert.True(PoESlotOptimizer.Core.Services.UpdateCheckerService.IsNewerVersion("0.36.0-beta.1", "0.36.0"));
        Assert.False(PoESlotOptimizer.Core.Services.UpdateCheckerService.IsNewerVersion("0.36.0", "v0.36.0"));
        Assert.False(PoESlotOptimizer.Core.Services.UpdateCheckerService.IsNewerVersion("0.36.0", "v0.35.9"));
        Assert.False(PoESlotOptimizer.Core.Services.UpdateCheckerService.IsNewerVersion("0.36.0", "0.36.0-rc.1"));

        // 2. Window bounds restoration clamps safely when an external monitor is disconnected
        var monitors = new List<(int X, int Y, int Width, int Height, double Scaling)>
        {
            (0, 0, 1920, 1040, 1.0)
        };
        var restored = PoESlotOptimizer.App.Services.UiPreferences.ResolveClampedWindowBounds(
            savedW: 1400, savedH: 900, savedX: 120, savedY: 80, minW: 880, minH: 580, monitors);
        Assert.True(restored.UseSavedPosition);
        Assert.Equal(1400, restored.Width);
        Assert.Equal(120, restored.X);

        // Saved on disconnected second monitor at X=2560 -> falls back safely onto primary monitor
        var detached = PoESlotOptimizer.App.Services.UiPreferences.ResolveClampedWindowBounds(
            savedW: 1400, savedH: 900, savedX: 2560, savedY: 100, minW: 880, minH: 580, monitors);
        Assert.False(detached.UseSavedPosition);
        Assert.InRange(detached.Width, 880, 1920);
        Assert.InRange(detached.Height, 580, 1040);

        // 3. Self-explanatory price freshness footer text & tooltip
        var now = new DateTime(2026, 12, 2, 18, 0, 0, DateTimeKind.Utc);
        var (unloadedText, unloadedTip) = MainViewModel.FormatPriceFreshness(null, TimeSpan.Zero, true, now);
        Assert.Equal("Prices not loaded", unloadedText);
        Assert.Contains("Refresh Prices", unloadedTip);

        var (recentText, recentTip) = MainViewModel.FormatPriceFreshness(now.AddMinutes(-4), TimeSpan.FromMinutes(41), false, now);
        Assert.Equal("Prices: 4m ago", recentText);
        Assert.Contains("41 min", recentTip);
        Assert.DoesNotContain("Cooldown:", recentText);
    }

    [Fact]
    public void StatefulLockToggles_DataDrivenCores_SlotUnits_AndEmptyFilterState_Work()
    {
        // 1. Verify BuildsDataGrid uses non-interactive vector badge (zero misleading DataGridCheckBoxColumn)
        var doc = XDocument.Load(LocateMainWindowXaml());
        var buildsGrid = doc.Descendants().First(e =>
            e.Name.LocalName == "DataGrid"
            && e.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value == "BuildsDataGrid");
        Assert.DoesNotContain(buildsGrid.Descendants(), e => e.Name.LocalName == "DataGridCheckBoxColumn");

        string tmpDb = Path.Combine(Path.GetTempPath(), $"poe_polish_{Guid.NewGuid():N}.db");
        try
        {
            using var vm = new MainViewModel(tmpDb);

            // 2. Strictly data-driven Discovered Cores: empty before Draft Builds has run (no a-priori guesses!)
            Assert.Empty(vm.DiscoveredArchetypes);
            Assert.False(vm.HasDiscoveredCores);
            Assert.True(vm.ShowPreDraftCoreHint);
            Assert.False(vm.ShowDiscoveredCorePills);

            // 3. SlotChoice unit-consistent formatting + empty-filter state + 1-click ResetBuildFilters
            vm.LoadBuildsForTest(
            [
                new EvaluatedBuild
                {
                    SkillName = "Armageddon Brand", Archetype = "Spell", TotalCostChaos = 2100, TotalCostDivines = 14.0,
                    EffectiveDps = 6_750_000, EffectiveHealthPool = 46_500, ClearScore = 100, EaseScore = 99, IsFeasible = true,
                    Slots =
                    [
                        new SlotChoice { Slot = "Weapon 1", Name = "Endgame Crafted Wand", ChaosPrice = 1800 },
                        new SlotChoice { Slot = "Body Armour", Name = "Armageddon Brand", ChaosPrice = 81 },
                        new SlotChoice { Slot = "Weapon 2", Name = "Tier 4 Caster Shield", ChaosPrice = 0 }
                    ]
                }
            ]);

            Assert.Equal(3, vm.SelectedBuildSlots.Count);
            Assert.Equal("12d", vm.SelectedBuildSlots[0].CostCompact);
            Assert.Equal("81c", vm.SelectedBuildSlots[1].CostCompact);
            Assert.Equal("—", vm.SelectedBuildSlots[2].CostCompact);

            // Filtering down to 0 matches activates empty-filter overlay; Clear Filters restores all rows
            vm.SkillFilterText = "NonExistentSkillXYZ";
            vm.CommitSkillFilterNow();
            Assert.Empty(vm.FilteredBuilds);
            Assert.True(vm.ShowNoMatchingBuildsEmptyState);
            Assert.True(vm.HasActiveBuildFilters);

            vm.ResetBuildFiltersCommand.Execute(null);
            Assert.Single(vm.FilteredBuilds);
            Assert.False(vm.ShowNoMatchingBuildsEmptyState);
            Assert.False(vm.HasActiveBuildFilters);

            // 4. Stateful bulk lock/unlock toggle buttons in View B Optimizer
            var character = new ImportedCharacterInfo
            {
                Level = 92,
                ClassName = "Ranger",
                AscendancyName = "Deadeye",
                AllocatedNodes = 110,
                AllocatedNodeIds = [101, 102],
                AnointNotable = "Charisma",
                MainSkillName = "Lightning Arrow",
                MainSkillSlot = "Body Armour",
                MainSupportNames = ["Trinity", "Inspiration"],
                EquippedItems =
                [
                    new ImportedItemEntry { Slot = "Gloves", Name = "Viper Grip", BaseType = "Slink Gloves", Rarity = "RARE" },
                    new ImportedItemEntry { Slot = "Belt", Name = "Gale Buckle", BaseType = "Stygian Vise", Rarity = "RARE" }
                ]
            };
            var baseline = new PoBEvalResult { Success = true, CombinedDps = 1_500_000, EffectiveHealthPool = 35_000 };
            vm.LoadOptimizerPreviewForTest(character, baseline, []);

            // Initially all locked -> neutral labels, Unlock All
            Assert.False(vm.IsOptGearUnlocked);
            Assert.False(vm.IsOptGemsUnlocked);
            Assert.False(vm.IsOptTreeUnlocked);
            Assert.False(vm.HasAnyOptUnlocked);
            Assert.Equal("Unlock Gear", vm.OptGearToggleLabel);
            Assert.Equal("Unlock Gems", vm.OptGemsToggleLabel);
            Assert.Equal("Unlock Tree", vm.OptTreeToggleLabel);
            Assert.Equal("Unlock All", vm.OptAllLockToggleLabel);

            // Click Unlock Gear -> highlights active & flips to Lock Gear; global button flips to Lock All
            vm.ToggleOptGearLockCommand.Execute(null);
            Assert.True(vm.IsOptGearUnlocked);
            Assert.Equal("Lock Gear", vm.OptGearToggleLabel);
            Assert.True(vm.HasAnyOptUnlocked);
            Assert.Equal("Lock All", vm.OptAllLockToggleLabel);

            // Manually re-lock 1 gear chip -> partial label Lock Gear (N-1/N)
            int gearTotal = vm.OptimizerGearChips.Count;
            Assert.True(gearTotal >= 2);
            vm.ToggleOptimizerChip(vm.OptimizerGearChips[0]);
            Assert.True(vm.IsOptGearUnlocked);
            Assert.Equal($"Lock Gear ({gearTotal - 1}/{gearTotal})", vm.OptGearToggleLabel);

            // Clicking Lock Gear (1/2) locks the remaining gear chip cleanly -> flips back to Unlock Gear & Unlock All
            vm.ToggleOptGearLockCommand.Execute(null);
            Assert.False(vm.IsOptGearUnlocked);
            Assert.Equal("Unlock Gear", vm.OptGearToggleLabel);
            Assert.False(vm.HasAnyOptUnlocked);
            Assert.Equal("Unlock All", vm.OptAllLockToggleLabel);

            // Clicking Unlock All unlocks Gear, Gems, and Tree together; clicking Lock All locks everything back
            vm.ToggleOptAllLockCommand.Execute(null);
            Assert.True(vm.IsOptGearUnlocked);
            Assert.True(vm.IsOptGemsUnlocked);
            Assert.True(vm.IsOptTreeUnlocked);
            Assert.Equal("Lock Gear", vm.OptGearToggleLabel);
            Assert.Equal("Lock Gems", vm.OptGemsToggleLabel);
            Assert.Equal("Lock Tree", vm.OptTreeToggleLabel);
            Assert.Equal("Lock All", vm.OptAllLockToggleLabel);

            vm.ToggleOptAllLockCommand.Execute(null);
            Assert.False(vm.HasAnyOptUnlocked);
            Assert.Equal("Unlock All", vm.OptAllLockToggleLabel);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(tmpDb)) File.Delete(tmpDb);
            if (File.Exists(tmpDb + ".evalcache.db")) File.Delete(tmpDb + ".evalcache.db");
        }
    }
}
