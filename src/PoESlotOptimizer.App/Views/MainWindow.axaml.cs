using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PoESlotOptimizer.App.Services;
using PoESlotOptimizer.App.ViewModels;
using PoESlotOptimizer.Core.Models;
using ScottPlot;

namespace PoESlotOptimizer.App.Views;

public partial class MainWindow : Window
{
    private const double DragDeadzoneDips = 6.0;
    private bool _isLeftMouseDown;
    private bool _isPanning;
    private Avalonia.Point _pressPos;
    private Avalonia.Point _lastDragPos;
    private AxisLimits? _defaultLimits;
    private double _lastNormalWidth = 1360;
    private double _lastNormalHeight = 860;
    private Avalonia.PixelPoint? _lastNormalPosition;

    public ScreenshotCaptureOptions? ScreenshotOptions { get; init; }

    public MainWindow()
    {
        InitializeComponent();
        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
        PositionChanged += (_, _) => CaptureNormalBounds();
        PropertyChanged += (_, args) =>
        {
            if (args.Property == WidthProperty || args.Property == HeightProperty || args.Property == WindowStateProperty)
                CaptureNormalBounds();
        };
        KeyDown += OnWindowKeyDown;

        // Disable ScottPlot's raw zero-deadzone mouse processor and handle chart input
        // via tunneling handlers with a 6 DIP drag deadzone so clicks never jitter/snap.
        FrontierPlot.UserInputProcessor.IsEnabled = false;
        FrontierPlot.AddHandler(InputElement.PointerPressedEvent, OnFrontierPlotPointerPressed, RoutingStrategies.Tunnel);
        FrontierPlot.AddHandler(InputElement.PointerMovedEvent, OnFrontierPlotPointerMoved, RoutingStrategies.Tunnel);
        FrontierPlot.AddHandler(InputElement.PointerReleasedEvent, OnFrontierPlotPointerReleased, RoutingStrategies.Tunnel);
        FrontierPlot.AddHandler(InputElement.PointerCaptureLostEvent, OnFrontierPlotPointerCaptureLost, RoutingStrategies.Tunnel);
        FrontierPlot.AddHandler(InputElement.PointerWheelChangedEvent, OnFrontierPlotPointerWheelChanged, RoutingStrategies.Tunnel);

        OptimizerFrontierPlot.UserInputProcessor.IsEnabled = false;
        OptimizerFrontierPlot.AddHandler(InputElement.PointerPressedEvent, OnOptPlotPointerPressed, RoutingStrategies.Tunnel);

        WireDesktopInputBehaviors();
    }

    private void WireDesktopInputBehaviors()
    {
        // Standard desktop search boxes: Enter / autocomplete pick / LostFocus commit immediately;
        // Escape closes dropdown first, then clears the filter on second press.
        ConfigureSearchAutoComplete(SkillFilterTextBox, () => (DataContext as MainViewModel)?.CommitSkillFilterNow(), () => (DataContext as MainViewModel)?.ClearSkillFilterCommand.Execute(null));
        ConfigureSearchAutoComplete(PriceSearchTextBox, () => (DataContext as MainViewModel)?.CommitPriceSearchNow(), () => (DataContext as MainViewModel)?.ClearPriceSearchCommand.Execute(null));
        ConfigureSearchAutoComplete(ArchetypePieceSearchBox, () => (DataContext as MainViewModel)?.CommitArchetypePieceInput(), () => (DataContext as MainViewModel)?.ClearArchetypePieceInputCommand.Execute(null));

        // PoB Import input: press Enter to import immediately, Escape to clear
        PoBImportTextBox.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && DataContext is MainViewModel vm && vm.ImportPoBCharacterCommand.CanExecute(null))
            {
                vm.ImportPoBCharacterCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                if (!string.IsNullOrEmpty(PoBImportTextBox.Text))
                {
                    PoBImportTextBox.Text = "";
                    e.Handled = true;
                }
                else
                {
                    FocusManager?.ClearFocus();
                    e.Handled = true;
                }
            }
        }, RoutingStrategies.Tunnel);

        // Standard desktop numeric boxes: Select-All on focus, never clamp mid-typing,
        // clamp + commit cleanly on Enter / LostFocus / Spin, and revert on Escape.
        NumericUpDown[] numericControls =
        [
            MaxSkillsNumeric, MaxUniquesNumeric,
            OptBudgetNumeric, OptRegretNumeric,
            ShockEffectNumeric, WitherStacksNumeric,
            BaselineIncDmgNumeric, BaselineIncSpeedNumeric, BaselineIncCritNumeric,
            BaselineCritMultiNumeric, SlotTaxNumeric, ResistTaxNumeric, MaxBudgetNumeric
        ];

        foreach (var num in numericControls)
        {
            ConfigureNumericInput(num, onCommit: num == MaxBudgetNumeric
                ? () => (DataContext as MainViewModel)?.CommitMaxBudgetNow()
                : null);
        }
    }

    private void ConfigureSearchAutoComplete(AutoCompleteBox box, Action commitNow, Action clearNow)
    {
        box.DropDownClosed += (_, _) =>
        {
            if (box.SelectedItem is not null)
                commitNow();
        };

        box.LostFocus += (_, _) => commitNow();

        box.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && !box.IsDropDownOpen)
            {
                commitNow();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                if (box.IsDropDownOpen)
                {
                    box.IsDropDownOpen = false;
                    e.Handled = true;
                }
                else if (!string.IsNullOrEmpty(box.Text))
                {
                    clearNow();
                    e.Handled = true;
                }
                else
                {
                    FocusManager?.ClearFocus();
                    e.Handled = true;
                }
            }
        }, RoutingStrategies.Tunnel);
    }

    private void ConfigureNumericInput(NumericUpDown num, Action? onCommit)
    {
        decimal? lastCommitted = num.Value;

        void CommitAndClamp()
        {
            decimal val = num.Value ?? lastCommitted ?? num.Minimum;
            decimal clamped = Math.Clamp(val, num.Minimum, num.Maximum);
            if (num.Value != clamped)
                num.Value = clamped;
            lastCommitted = clamped;
            onCommit?.Invoke();
        }

        num.GotFocus += (_, _) =>
        {
            lastCommitted = num.Value ?? lastCommitted;
            Dispatcher.UIThread.Post(() =>
            {
                var tb = num.GetVisualDescendants().OfType<TextBox>().FirstOrDefault();
                tb?.SelectAll();
            }, DispatcherPriority.Input);
        };

        num.LostFocus += (_, _) => CommitAndClamp();

        num.Spinned += (_, _) =>
        {
            Dispatcher.UIThread.Post(CommitAndClamp, DispatcherPriority.Input);
        };

        num.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitAndClamp();
                FocusManager?.ClearFocus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                if (lastCommitted.HasValue)
                    num.Value = lastCommitted.Value;
                onCommit?.Invoke();
                FocusManager?.ClearFocus();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
    }

    private void FocusAndSelectAutoComplete(AutoCompleteBox box)
    {
        box.Focus();
        Dispatcher.UIThread.Post(() =>
        {
            var tb = box.GetVisualDescendants().OfType<TextBox>().FirstOrDefault();
            if (tb is not null)
            {
                tb.Focus();
                tb.SelectAll();
            }
        }, DispatcherPriority.Input);
    }

    private void CaptureNormalBounds()
    {
        if (WindowState != WindowState.Normal) return;
        if (Width >= MinWidth && !double.IsNaN(Width)) _lastNormalWidth = Width;
        if (Height >= MinHeight && !double.IsNaN(Height)) _lastNormalHeight = Height;
        _lastNormalPosition = Position;
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (ScreenshotOptions is not null) return;
        if (DataContext is not MainViewModel vm) return;
        CaptureNormalBounds();
        var prefs = vm.Preferences;
        prefs.WindowWidth = Math.Round(_lastNormalWidth);
        prefs.WindowHeight = Math.Round(_lastNormalHeight);
        if (_lastNormalPosition is { } pos)
        {
            prefs.WindowX = pos.X;
            prefs.WindowY = pos.Y;
        }
        prefs.WindowMaximized = WindowState == WindowState.Maximized;
        prefs.Save();
    }

    private async void OnWindowOpened(object? sender, EventArgs e)
    {
        if (ScreenshotOptions is { } shot)
        {
            WindowState = WindowState.Normal;
            Width = shot.Width;
            Height = shot.Height;
        }
        else
        {
            // Restore saved window bounds clamped safely onto attached monitors (handles unplugged displays & DPI changes)
            var monitors = Screens.All
                .OrderByDescending(s => s.IsPrimary)
                .Select(s => (s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height, s.Scaling))
                .ToList();

            var prefs = (DataContext as MainViewModel)?.Preferences;
            var resolved = PoESlotOptimizer.App.Services.UiPreferences.ResolveClampedWindowBounds(
                prefs?.WindowWidth, prefs?.WindowHeight, prefs?.WindowX, prefs?.WindowY,
                MinWidth, MinHeight, monitors);

            Width = resolved.Width;
            Height = resolved.Height;
            _lastNormalWidth = resolved.Width;
            _lastNormalHeight = resolved.Height;
            if (resolved.UseSavedPosition)
            {
                Position = new Avalonia.PixelPoint(resolved.X, resolved.Y);
                _lastNormalPosition = Position;
            }
            if (prefs?.WindowMaximized == true)
                WindowState = WindowState.Maximized;
        }

        if (DataContext is MainViewModel vm)
        {
            vm.ChartNeedsRefresh += UpdateFrontierPlot;
            vm.OptimizerChartNeedsRefresh += UpdateOptimizerFrontierPlot;
            vm.ThemeChanged += _ =>
            {
                UpdateFrontierPlot(resetLimits: false);
                UpdateOptimizerFrontierPlot(resetLimits: false);
            };
            UpdateFrontierPlot(resetLimits: true);
            UpdateOptimizerFrontierPlot(resetLimits: true);

            if (ScreenshotOptions is { IsLiveVideoDemo: true } videoOpts)
            {
                await RunLiveDemoVideoCaptureAsync(vm, videoOpts);
                return;
            }

            await vm.InitializeAsync();

            if (ScreenshotOptions is { } shotOpts)
            {
                await RunAutomatedScreenshotCaptureAsync(vm, shotOpts);
            }
        }
    }

    private async Task CaptureWindowPngAsync(string filePath, ScreenshotCaptureOptions opts)
    {
        UpdateFrontierPlot(resetLimits: true);
        UpdateOptimizerFrontierPlot(resetLimits: true);
        UpdateLayout();
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
        await Task.Delay(320);
        UpdateLayout();
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);

        double dipW = Bounds.Width > 0 ? Bounds.Width : opts.Width;
        double dipH = Bounds.Height > 0 ? Bounds.Height : opts.Height;
        int pxW = Math.Max(1, (int)Math.Round(dipW * opts.Scale));
        int pxH = Math.Max(1, (int)Math.Round(dipH * opts.Scale));
        var dpi = new Vector(96.0 * opts.Scale, 96.0 * opts.Scale);

        string? outDir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        using var rtb = new RenderTargetBitmap(new Avalonia.PixelSize(pxW, pxH), dpi);
        rtb.Render(this);
        rtb.Save(filePath);
    }

    private async Task RunLiveDemoVideoCaptureAsync(MainViewModel vm, ScreenshotCaptureOptions opts)
    {
        System.Diagnostics.Process? ffProc = null;
        DispatcherTimer? timer = null;
        Task? writerTask = null;
        System.Threading.Channels.Channel<byte[]>? frameChannel = null;

        try
        {
            string outPath = opts.RecordVideoPath!;
            string? outDir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

            // Attach lightweight visual-only cursor & click-ripple overlay on top of Window Content
            var cursorOverlay = new Canvas { IsHitTestVisible = false };
            var clickRing = new Avalonia.Controls.Shapes.Ellipse
            {
                Width = 28,
                Height = 28,
                Stroke = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#6CD4CE")),
                StrokeThickness = 2.2,
                Fill = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(48, 108, 212, 206)),
                Opacity = 0,
                IsHitTestVisible = false
            };
            var cursorArrow = new Avalonia.Controls.Shapes.Path
            {
                Data = Avalonia.Media.Geometry.Parse("M 0,0 L 0,18 L 4.5,14 L 7.8,20.5 L 10.4,19.2 L 7.2,12.8 L 13,12.8 Z"),
                Fill = Avalonia.Media.Brushes.White,
                Stroke = Avalonia.Media.Brushes.Black,
                StrokeThickness = 1.25,
                IsHitTestVisible = false
            };
            cursorOverlay.Children.Add(clickRing);
            cursorOverlay.Children.Add(cursorArrow);

            if (Content is Control existingRoot)
            {
                Content = null;
                var hostPanel = new Panel();
                hostPanel.Children.Add(existingRoot);
                hostPanel.Children.Add(cursorOverlay);
                Content = hostPanel;
            }

            double curX = opts.Width * 0.48;
            double curY = opts.Height * 0.45;
            void SetCursor(double x, double y)
            {
                curX = x;
                curY = y;
                Canvas.SetLeft(cursorArrow, x);
                Canvas.SetTop(cursorArrow, y);
            }
            SetCursor(curX, curY);

            // Start from authentic clean first-launch Build Finder state (empty chart/table until Draft Builds finishes)
            vm.ResetDisplayedBuildsForDemo();
            UpdateFrontierPlot(resetLimits: true);
            UpdateLayout();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);

            double dipW = Bounds.Width > 0 ? Bounds.Width : opts.Width;
            double dipH = Bounds.Height > 0 ? Bounds.Height : opts.Height;
            int pxW = Math.Max(2, ((int)Math.Round(dipW * opts.Scale)) & ~1);
            int pxH = Math.Max(2, ((int)Math.Round(dipH * opts.Scale)) & ~1);
            var dpi = new Vector(96.0 * opts.Scale, 96.0 * opts.Scale);

            // Pipe live PNG frames directly into FFmpeg -> lossless intermediate MP4 (zero disk frame clutter)
            ffProc = new System.Diagnostics.Process
            {
                StartInfo = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = $"-y -v warning -f image2pipe -vcodec png -framerate {opts.Fps} -i - -c:v libx264 -pix_fmt yuv420p -crf 12 -preset ultrafast \"{outPath}\"",
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            ffProc.Start();

            frameChannel = System.Threading.Channels.Channel.CreateBounded<byte[]>(
                new System.Threading.Channels.BoundedChannelOptions(48)
                {
                    FullMode = System.Threading.Channels.BoundedChannelFullMode.Wait,
                    SingleReader = true,
                    SingleWriter = true
                });

            var stdin = ffProc.StandardInput.BaseStream;
            var reader = frameChannel.Reader;
            writerTask = Task.Run(async () =>
            {
                await foreach (var pngBytes in reader.ReadAllAsync())
                {
                    await stdin.WriteAsync(pngBytes, 0, pngBytes.Length);
                }
                await stdin.FlushAsync();
                stdin.Close();
            });

            int captureStride = 1; // 1 = real-time 1x, 2 = 2x smooth speed during long waits, 3 = 3x
            int tickCount = 0;
            bool capturing = false;
            using var rtb = new RenderTargetBitmap(new Avalonia.PixelSize(pxW, pxH), dpi);

            void CaptureSingleFrame()
            {
                if (capturing || frameChannel is null) return;
                capturing = true;
                try
                {
                    rtb.Render(this);
                    using var ms = new MemoryStream(180_000);
                    rtb.Save(ms);
                    frameChannel.Writer.TryWrite(ms.ToArray());
                }
                finally
                {
                    capturing = false;
                }
            }

            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(25, 1000.0 / opts.Fps)) };
            timer.Tick += (_, _) =>
            {
                tickCount++;
                if (captureStride > 1 && (tickCount % captureStride) != 0)
                    return;
                CaptureSingleFrame();
            };

            CaptureSingleFrame();
            timer.Start();

            Avalonia.Point CenterOf(Control ctrl, double dx = 0, double dy = 0)
            {
                var pt = ctrl.TranslatePoint(new Avalonia.Point(ctrl.Bounds.Width * 0.5 + dx, ctrl.Bounds.Height * 0.5 + dy), this);
                return pt ?? new Avalonia.Point(curX, curY);
            }

            async Task GlideCursorAsync(Avalonia.Point target, int durationMs = 520)
            {
                double sx = curX, sy = curY;
                int steps = Math.Max(6, (int)Math.Round(durationMs / (1000.0 / opts.Fps)));
                for (int i = 1; i <= steps; i++)
                {
                    double t = (double)i / steps;
                    // Smooth cubic ease-in-out
                    double ease = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
                    SetCursor(sx + (target.X - sx) * ease, sy + (target.Y - sy) * ease);
                    await Task.Delay(Math.Max(15, durationMs / steps));
                }
            }

            async Task PulseClickAsync()
            {
                for (int i = 0; i < 6; i++)
                {
                    double t = i / 5.0;
                    double size = 14 + t * 24;
                    clickRing.Width = size;
                    clickRing.Height = size;
                    Canvas.SetLeft(clickRing, curX - size * 0.5 + 2);
                    Canvas.SetTop(clickRing, curY - size * 0.5 + 2);
                    clickRing.Opacity = (1.0 - t) * 0.9;
                    await Task.Delay(32);
                }
                clickRing.Opacity = 0;
            }

            // 1. Live initial startup & PoB engine load (2x brisk bar sweep; workers keep warming in background!)
            captureStride = 2;
            var initTask = vm.InitializeAsync();
            // Gentle immediate cursor motion so frame 1 never looks like a static image
            await GlideCursorAsync(new Avalonia.Point(opts.Width * 0.56, opts.Height * 0.30), 650);
            await initTask;
            captureStride = 1;

            // 2. Immediately glide to "Refresh Prices", click it, and show live poe.ninja refresh (zero dead air)
            await GlideCursorAsync(CenterOf(RefreshEconomyButton), 420);
            await PulseClickAsync();
            vm.ForceEconomyRefresh = true;
            var refreshTask = vm.RefreshEconomyCommand.CanExecute(null)
                ? vm.RefreshEconomyCommand.ExecuteAsync(null)
                : Task.CompletedTask;
            await GlideCursorAsync(new Avalonia.Point(curX, curY + 42), 260);
            await refreshTask;
            await Task.Delay(80);

            // 3. Immediately glide to "Draft Builds", click it, and sweep live progress bar briskly (6x during sweep)
            await GlideCursorAsync(CenterOf(UnifiedOptimizeButton), 420);
            await PulseClickAsync();
            captureStride = 6;
            var draftTask = vm.UnifiedOptimizeCommand.CanExecute(null)
                ? vm.UnifiedOptimizeCommand.ExecuteAsync(null)
                : Task.CompletedTask;
            await GlideCursorAsync(new Avalonia.Point(curX - 40, curY + 50), 280);
            await draftTask;
            captureStride = 1;
            await Task.Delay(750);

            // 4. Glide down to click another drafted build in the table & inspect its breakdown live
            if (vm.FilteredBuilds.Count >= 4)
            {
                var rowTarget = CenterOf(BuildsDataGrid, dx: -240, dy: 28);
                await GlideCursorAsync(rowTarget, 460);
                await PulseClickAsync();
                vm.SelectedBuild = vm.FilteredBuilds[3];
                await Task.Delay(900);
            }

            // 5. Glide to Goal selector, switch to Boss Rusher, highlight top boss-DPS pick
            await GlideCursorAsync(CenterOf(ChartAxisComboBox), 440);
            await PulseClickAsync();
            vm.SelectedChartAxisMode = "Boss Rusher";
            var bossPick = vm.FilteredBuilds.OrderByDescending(b => b.PoBDps).FirstOrDefault();
            if (bossPick is not null)
                vm.SelectedBuild = bossPick;
            await Task.Delay(1100);

            // 6. Switch back to All-Rounder #1 Best Value pick & hold cleanly 2.0s at the end so viewers can read it
            await GlideCursorAsync(CenterOf(ChartAxisComboBox), 300);
            await PulseClickAsync();
            vm.SelectedChartAxisMode = "All-Rounder";
            var topPick = vm.FilteredBuilds.FirstOrDefault(b => b.IsParetoOptimal)
                ?? vm.FilteredBuilds.FirstOrDefault();
            if (topPick is not null)
                vm.SelectedBuild = topPick;
            await GlideCursorAsync(new Avalonia.Point(opts.Width * 0.48, opts.Height * 0.45), 360);
            await Task.Delay(2000);

            timer.Stop();
            frameChannel.Writer.Complete();
            await writerTask;
            await ffProc.WaitForExitAsync();
            if (ffProc.ExitCode != 0)
            {
                string err = await ffProc.StandardError.ReadToEndAsync();
                throw new InvalidOperationException($"ffmpeg exited with code {ffProc.ExitCode}: {err}");
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Live demo capture failed: {ex}");
            Environment.ExitCode = 1;
        }
        finally
        {
            timer?.Stop();
            frameChannel?.Writer.TryComplete();
            if (writerTask is not null)
            {
                try { await writerTask; } catch { }
            }
            if (ffProc is not null)
            {
                try { if (!ffProc.HasExited) ffProc.Kill(entireProcessTree: true); } catch { }
                ffProc.Dispose();
            }
            Close();
        }
    }

    private async Task RunAutomatedScreenshotCaptureAsync(MainViewModel vm, ScreenshotCaptureOptions opts)
    {
        try
        {
            await vm.WaitForBackgroundWarmupAsync();

            if (opts.RunDraft)
            {
                if (opts.MaxSkills > 0)
                    vm.MaxSkillsToEvaluate = Math.Min(vm.MaxSkillsLimit, opts.MaxSkills);

                if (vm.RunOptimizationCommand.CanExecute(null))
                    await vm.RunOptimizationCommand.ExecuteAsync(null);

                if (vm.SelectedBuild is null)
                    vm.SelectedBuild = vm.FilteredBuilds.FirstOrDefault(b => b.IsParetoOptimal)
                        ?? vm.FilteredBuilds.FirstOrDefault();
            }

            await CaptureWindowPngAsync(opts.OutputPath, opts);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Screenshot capture failed: {ex}");
            Environment.ExitCode = 1;
        }
        finally
        {
            Close();
        }
    }

    private static void OpenExternalUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void OnOpenUpdateReleaseClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            OpenExternalUrl(vm.LatestReleaseUrl);
    }

    private void OnOpenGitHubClicked(object? sender, RoutedEventArgs e)
        => OpenExternalUrl(PoESlotOptimizer.Core.Services.UpdateCheckerService.RepoUrl);

    private void OnReportIssueClicked(object? sender, RoutedEventArgs e)
        => OpenExternalUrl(PoESlotOptimizer.Core.Services.UpdateCheckerService.IssuesUrl);

    private void OnOpenDataFolderClicked(object? sender, RoutedEventArgs e)
    {
        try
        {
            string dir = PoESlotOptimizer.App.Services.UiPreferences.DataDirectoryPath;
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            if (DataContext is MainViewModel vm)
                vm.StatusMessage = $"Could not open data folder: {ex.Message}";
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;

        // Escape cancels an in-progress draft or optimization run when no text input consumed it
        if (e.Key == Key.Escape && !e.Handled && vm.IsBusy && vm.CancelOperationCommand.CanExecute(null))
        {
            vm.CancelOperationCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;

        if (e.Key == Key.F)
        {
            var target = MainTabs.SelectedIndex switch
            {
                1 => PriceSearchTextBox,
                _ => ArchetypePieceSearchBox
            };
            FocusAndSelectAutoComplete(target);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && vm.UnifiedOptimizeCommand.CanExecute(null))
        {
            FocusManager?.ClearFocus();
            vm.UnifiedOptimizeCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnAddArchetypeChipClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ArchetypeChip chip } && DataContext is MainViewModel vm)
            vm.AddChipToWorkbench(chip);
    }

    private void OnRemoveArchetypeChipClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ArchetypeChip chip } && DataContext is MainViewModel vm)
            vm.RemoveChipFromWorkbench(chip);
    }

    private void OnCommitArchetypePieceClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.CommitArchetypePieceInput();
    }

    private void OnSelectClusterStarterClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DiscoveredArchetypeCluster cluster } && DataContext is MainViewModel vm)
            vm.LoadClusterIntoWorkbench(cluster);
    }

    private async void OnDraftFromClusterClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DiscoveredArchetypeCluster cluster } && DataContext is MainViewModel vm)
            await vm.DraftFromClusterAsync(cluster);
    }

    private void OnToggleOptimizerChipClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: OptimizerToggleChip chip } && DataContext is MainViewModel vm)
            vm.ToggleOptimizerChip(chip);
    }

    private async void OnToggleApplyPerturbationClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BuildPerturbation p } && DataContext is MainViewModel vm)
            await vm.ToggleApplyPerturbationAsync(p);
    }

    private static async Task FlashCopiedFeedbackAsync(Button? btn, string originalLabel)
    {
        if (btn is null) return;
        btn.Content = "Copied";
        await Task.Delay(1600);
        if (Equals(btn.Content, "Copied"))
            btn.Content = originalLabel;
    }

    private async void OnCopyShoppingListClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || !vm.HasActiveDiffs) return;
        try
        {
            string? text = vm.BuildActiveShoppingChecklistText();
            if (!string.IsNullOrWhiteSpace(text) && Clipboard is not null)
            {
                await Clipboard.SetTextAsync(text);
                vm.StatusMessage = "Copied shopping and respec checklist.";
                _ = FlashCopiedFeedbackAsync(sender as Button, "Copy Shopping List");
            }
            else
            {
                vm.StatusMessage = "No active character diff to copy.";
            }
        }
        catch (Exception ex)
        {
            vm.StatusMessage = $"Copy shopping list failed: {ex.Message}";
        }
    }

    private async void OnCopyOptimizedPoBCodeClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || !vm.HasImportedCharacter) return;
        try
        {
            vm.StatusMessage = "Generating Path of Building import code...";
            string? code = await vm.GenerateOptimizedPoBCodeAsync();
            if (!string.IsNullOrWhiteSpace(code) && Clipboard is not null)
            {
                await Clipboard.SetTextAsync(code);
                vm.StatusMessage = "Copied optimized Path of Building code.";
                _ = FlashCopiedFeedbackAsync(sender as Button, "Copy PoB Code");
            }
            else
            {
                vm.StatusMessage = "Could not generate Path of Building code.";
            }
        }
        catch (Exception ex)
        {
            vm.StatusMessage = $"Copy PoB code failed: {ex.Message}";
        }
    }

    private async void OnCopyPoBCodeClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || vm.SelectedBuild is null) return;
        try
        {
            vm.StatusMessage = $"Generating Path of Building code for {vm.SelectedBuild.SkillName}...";
            string? code = await vm.GeneratePoBExportCodeAsync(vm.SelectedBuild);
            if (!string.IsNullOrWhiteSpace(code) && Clipboard is not null)
            {
                await Clipboard.SetTextAsync(code);
                vm.StatusMessage = $"Copied Path of Building code for {vm.SelectedBuild.SkillName} ({vm.SelectedBuild.BudgetTierLabel}).";
                _ = FlashCopiedFeedbackAsync(sender as Button, "Copy PoB Code");
            }
            else
            {
                vm.StatusMessage = "Could not generate Path of Building code for this build.";
            }
        }
        catch (Exception ex)
        {
            vm.StatusMessage = $"Copy PoB code failed: {ex.Message}";
        }
    }

    private Pixel ToPlotPixel(Avalonia.Point pos)
    {
        var fig = FrontierPlot.Plot.LastRender.FigureRect;
        double boundsW = FrontierPlot.Bounds.Width;
        double boundsH = FrontierPlot.Bounds.Height;
        if (fig.Width > 0 && fig.Height > 0 && boundsW > 0 && boundsH > 0)
        {
            return new Pixel(
                (float)(pos.X * (fig.Width / boundsW)),
                (float)(pos.Y * (fig.Height / boundsH)));
        }

        double renderScale = VisualRoot?.RenderScaling ?? 1.0;
        return new Pixel((float)(pos.X * renderScale), (float)(pos.Y * renderScale));
    }

    private void ResetFrontierView()
    {
        _isLeftMouseDown = false;
        _isPanning = false;
        FrontierPlot.Cursor = Cursor.Default;
        if (_defaultLimits is { } def)
        {
            FrontierPlot.Plot.Axes.SetLimits(def);
            FrontierPlot.Refresh();
        }
        else
        {
            UpdateFrontierPlot(resetLimits: true);
        }
    }

    private void OnFrontierPlotPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Clicking the chart clears focus from any active text/number box so edits commit cleanly
        FocusManager?.ClearFocus();

        var props = e.GetCurrentPoint(FrontierPlot).Properties;

        // Middle-click or double left-click cleanly resets zoom/pan to default Dual Pareto bounds
        if (props.IsMiddleButtonPressed || (props.IsLeftButtonPressed && e.ClickCount >= 2))
        {
            ResetFrontierView();
            e.Handled = true;
            return;
        }

        if (!props.IsLeftButtonPressed) return;

        _pressPos = e.GetPosition(FrontierPlot);
        _lastDragPos = _pressPos;
        _isLeftMouseDown = true;
        _isPanning = false;
        e.Pointer.Capture(FrontierPlot);
        e.Handled = true;
    }

    private void OnFrontierPlotPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isLeftMouseDown) return;

        var pos = e.GetPosition(FrontierPlot);
        if (!_isPanning)
        {
            double dx = pos.X - _pressPos.X;
            double dy = pos.Y - _pressPos.Y;
            if (dx * dx + dy * dy < DragDeadzoneDips * DragDeadzoneDips)
                return;

            // Crossed the 6 DIP deadzone: anchor pan at current cursor to avoid any initial jump
            _isPanning = true;
            _lastDragPos = pos;
            FrontierPlot.Cursor = new Cursor(StandardCursorType.SizeAll);
            e.Handled = true;
            return;
        }

        var cPrev = FrontierPlot.Plot.GetCoordinates(ToPlotPixel(_lastDragPos));
        var cCurr = FrontierPlot.Plot.GetCoordinates(ToPlotPixel(pos));
        double deltaX = cPrev.X - cCurr.X;
        double deltaY = cPrev.Y - cCurr.Y;
        if (double.IsFinite(deltaX) && double.IsFinite(deltaY))
        {
            var lim = FrontierPlot.Plot.Axes.GetLimits();
            FrontierPlot.Plot.Axes.SetLimits(
                lim.Left + deltaX, lim.Right + deltaX,
                lim.Bottom + deltaY, lim.Top + deltaY);
            FrontierPlot.Refresh();
        }

        _lastDragPos = pos;
        e.Handled = true;
    }

    private void OnFrontierPlotPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isLeftMouseDown) return;

        bool wasPanning = _isPanning;
        _isLeftMouseDown = false;
        _isPanning = false;
        FrontierPlot.Cursor = Cursor.Default;
        if (e.Pointer.Captured == FrontierPlot)
            e.Pointer.Capture(null);

        // Only fire dot selection when the pointer stayed inside the 6 DIP deadzone
        if (!wasPanning)
            SelectNearestBuildAt(e.GetPosition(FrontierPlot));

        e.Handled = true;
    }

    private void OnFrontierPlotPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _isLeftMouseDown = false;
        _isPanning = false;
        FrontierPlot.Cursor = Cursor.Default;
    }

    private void OnFrontierPlotPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (Math.Abs(e.Delta.Y) < 1e-6) return;

        var lim = FrontierPlot.Plot.Axes.GetLimits();
        double curXSpan = Math.Max(1e-6, lim.Right - lim.Left);
        double curYSpan = Math.Max(1e-6, lim.Top - lim.Bottom);

        double zoomFactor = e.Delta.Y > 0 ? 0.85 : (1.0 / 0.85);
        double newXSpan = Math.Clamp(curXSpan * zoomFactor, 0.08, 16.0);
        double newYSpan = Math.Clamp(curYSpan * zoomFactor, 0.20, 10.0);

        var c = FrontierPlot.Plot.GetCoordinates(ToPlotPixel(e.GetPosition(FrontierPlot)));
        double fx = double.IsFinite(c.X) ? Math.Clamp((c.X - lim.Left) / curXSpan, 0.0, 1.0) : 0.5;
        double fy = double.IsFinite(c.Y) ? Math.Clamp((c.Y - lim.Bottom) / curYSpan, 0.0, 1.0) : 0.5;

        double anchorX = lim.Left + fx * curXSpan;
        double anchorY = lim.Bottom + fy * curYSpan;
        double left = anchorX - fx * newXSpan;
        double bottom = anchorY - fy * newYSpan;

        FrontierPlot.Plot.Axes.SetLimits(left, left + newXSpan, bottom, bottom + newYSpan);
        FrontierPlot.Refresh();
        e.Handled = true;
    }

    private void SelectNearestBuildAt(Avalonia.Point pos)
    {
        if (DataContext is not MainViewModel vm) return;
        var builds = vm.CurrentDisplayedBuilds;
        if (builds.Count == 0) return;

        var mode = vm.ActiveFrontierAxisMode;
        var coords = FrontierPlot.Plot.GetCoordinates(ToPlotPixel(pos));
        var limits = FrontierPlot.Plot.Axes.GetLimits();
        double xSpan = Math.Max(1e-6, limits.Right - limits.Left);
        double ySpan = Math.Max(1e-6, limits.Top - limits.Bottom);

        EvaluatedBuild? nearest = null;
        double bestDist = double.MaxValue;

        foreach (var b in builds)
        {
            double bx = GetChartX(b, mode);
            double by = GetChartY(b, mode);
            double dx = (bx - coords.X) / xSpan;
            double dy = (by - coords.Y) / ySpan;
            double d = dx * dx + dy * dy;
            if (d < bestDist)
            {
                bestDist = d;
                nearest = b;
            }
        }

        if (nearest is not null && bestDist < 0.06 * 0.06)
            vm.SelectedBuild = nearest;
    }

    private static double GetChartX(EvaluatedBuild b, FrontierAxisMode mode) => mode switch
    {
        FrontierAxisMode.AllRounder or FrontierAxisMode.ChillMapper or FrontierAxisMode.DpsVsCost =>
            Math.Log10(Math.Max(10.0, b.TotalCostChaos)),
        FrontierAxisMode.DpsVsEhp =>
            Math.Log10(Math.Max(0.1, b.SurvivabilityScore > 0 ? b.SurvivabilityScore : (b.EffectiveHealthPool > 0 ? b.EffectiveHealthPool / 36_000.0 : Math.Max(0.1, b.Life * 3.0 / 36_000.0)))),
        _ => b.ScalingEfficiency
    };

    private static double GetChartY(EvaluatedBuild b, FrontierAxisMode mode) => mode switch
    {
        FrontierAxisMode.AllRounder => Math.Log10(Math.Max(1000.0, b.AllRounderScore)),
        FrontierAxisMode.ChillMapper => b.MapperScore,
        FrontierAxisMode.DpsVsCost or FrontierAxisMode.DpsVsEhp => Math.Log10(Math.Max(1000.0, b.EffectiveDps)),
        _ => Math.Log10(Math.Max(10.0, b.DpsPerChaos))
    };

    private void StylePlotForTheme(bool isDark)
    {
        var plot = FrontierPlot.Plot;
        if (isDark)
        {
            plot.FigureBackground.Color = Color.FromHex("#161920");
            plot.DataBackground.Color = Color.FromHex("#12151B");
            plot.Axes.Color(Color.FromHex("#939CAE"));
            plot.Grid.MajorLineColor = Color.FromHex("#222733");
            plot.Legend.BackgroundColor = Color.FromHex("#1B1F28");
            plot.Legend.OutlineColor = Color.FromHex("#2D3443");
            plot.Legend.FontColor = Color.FromHex("#ECEEF2");
        }
        else
        {
            plot.FigureBackground.Color = Color.FromHex("#FFFFFF");
            plot.DataBackground.Color = Color.FromHex("#F6F7F9");
            plot.Axes.Color(Color.FromHex("#3F4858"));
            plot.Grid.MajorLineColor = Color.FromHex("#E2E6EE");
            plot.Legend.BackgroundColor = Color.FromHex("#FFFFFF");
            plot.Legend.OutlineColor = Color.FromHex("#D5DBE5");
            plot.Legend.FontColor = Color.FromHex("#1A1E26");
        }
        plot.Axes.Left.Label.FontSize = 11.5f;
        plot.Axes.Bottom.Label.FontSize = 11.5f;
        plot.Legend.FontSize = 10.5f;
        plot.Legend.OutlineWidth = 0;
        plot.Legend.ShadowColor = Colors.Transparent;
        plot.Legend.BackgroundColor = Colors.Transparent;
    }

    private ScottPlot.Panels.LegendPanel? _frontierLegendPanel;
    private ScottPlot.Panels.LegendPanel? _optLegendPanel;

    private static void ClearExternalLegend(ScottPlot.Plot plot, ref ScottPlot.Panels.LegendPanel? slot)
    {
        if (slot is not null)
        {
            plot.Axes.Remove(slot);
            slot = null;
        }
    }

    private static void ShowSingleBottomLegend(ScottPlot.Plot plot, ref ScottPlot.Panels.LegendPanel? slot)
    {
        ClearExternalLegend(plot, ref slot);
        slot = plot.ShowLegend(Edge.Bottom);
        slot.Legend.Orientation = Orientation.Horizontal;
        slot.Legend.Alignment = Alignment.MiddleCenter;
        slot.Legend.TightHorizontalWrapping = true;
        slot.Legend.Padding = new PixelPadding(8, 2);
        slot.Legend.InterItemPadding = new PixelPadding(12, 2);
    }

    private static string TruncateLegend(string text, int maxLen = 22)
        => string.IsNullOrWhiteSpace(text) ? ""
            : (text.Length <= maxLen ? text : text[..(maxLen - 1)].TrimEnd() + "…");

    private void UpdateFrontierPlot(bool resetLimits)
    {
        if (DataContext is not MainViewModel vm) return;

        var plot = FrontierPlot.Plot;
        var prevLimits = plot.Axes.GetLimits();
        bool preserveViewport = !resetLimits
            && _defaultLimits.HasValue
            && prevLimits.HasArea
            && double.IsFinite(prevLimits.Left)
            && double.IsFinite(prevLimits.Right)
            && double.IsFinite(prevLimits.Bottom)
            && double.IsFinite(prevLimits.Top);

        plot.Clear();
        bool isDark = vm.IsDarkTheme;
        var mode = vm.ActiveFrontierAxisMode;
        StylePlotForTheme(isDark);

        if (mode == FrontierAxisMode.AllRounder)
        {
            plot.XLabel("Effective Cost (log)");
            plot.YLabel("All-Rounder Score");
            plot.Axes.Bottom.SetTicks([1.0, 1.7, 2.3, 3.0, 3.7, 4.3], ["10c", "50c", "200c", "1k c", "5k c", "20k c"]);
            plot.Axes.Left.SetTicks([4.0, 4.7, 5.3, 6.0, 6.7, 7.3], ["10k", "50k", "200k", "1M", "5M", "20M"]);
        }
        else if (mode == FrontierAxisMode.ChillMapper)
        {
            plot.XLabel("Effective Cost (log)");
            plot.YLabel("Chill Mapper Score");
            plot.Axes.Bottom.SetTicks([1.0, 1.7, 2.3, 3.0, 3.7, 4.3], ["10c", "50c", "200c", "1k c", "5k c", "20k c"]);
        }
        else if (mode == FrontierAxisMode.DpsVsCost)
        {
            plot.XLabel("Effective Cost (log)");
            plot.YLabel("Adjusted Boss DPS");
            plot.Axes.Bottom.SetTicks([1.0, 1.7, 2.3, 3.0, 3.7, 4.3], ["10c", "50c", "200c", "1k c", "5k c", "20k c"]);
            plot.Axes.Left.SetTicks([4.0, 4.7, 5.3, 6.0, 6.7, 7.3], ["10k", "50k", "200k", "1M", "5M", "20M"]);
        }
        else if (mode == FrontierAxisMode.DpsVsEhp)
        {
            plot.XLabel("Survivability Index (log)");
            plot.YLabel("Adjusted Full DPS");
            plot.Axes.Bottom.SetTicks([-0.52, -0.30, 0.0, 0.30, 0.50, 0.70, 1.0], ["0.3x", "0.5x", "1.0x", "2.0x", "3.2x", "5.0x", "10x"]);
            plot.Axes.Left.SetTicks([4.0, 4.7, 5.3, 6.0, 6.7, 7.3], ["10k", "50k", "200k", "1M", "5M", "20M"]);
        }
        else
        {
            plot.XLabel("Scaling Efficiency");
            plot.YLabel("Max Scaling (DPS/c)");
            plot.Axes.Left.SetTicks([2, 3, 4, 5, 6], ["100", "1k", "10k", "100k", "1M"]);
        }

        var builds = vm.CurrentDisplayedBuilds;
        if (builds.Count == 0)
        {
            ClearExternalLegend(plot, ref _frontierLegendPanel);
            plot.HideLegend();
            _defaultLimits = mode switch
            {
                FrontierAxisMode.AllRounder or FrontierAxisMode.DpsVsCost => new AxisLimits(1.0, 4.0, 4.0, 7.0),
                FrontierAxisMode.ChillMapper => new AxisLimits(1.0, 4.0, 20.0, 100.0),
                FrontierAxisMode.DpsVsEhp => new AxisLimits(-0.5, 0.9, 4.0, 7.0),
                _ => new AxisLimits(0.0, 3.0, 2.0, 5.5)
            };
            plot.Axes.SetLimits(_defaultLimits.Value);
            var lim0 = _defaultLimits.Value;
            var hint = plot.Add.Text("1. Refresh Prices  →  2. Click 'Draft Builds'  →  Select any dot & Copy PoB Code",
                (lim0.Left + lim0.Right) * 0.5, (lim0.Bottom + lim0.Top) * 0.5);
            hint.LabelAlignment = Alignment.MiddleCenter;
            hint.LabelFontSize = 12.5f;
            hint.LabelFontColor = isDark ? Color.FromHex("#8590A3") : Color.FromHex("#64748B");
            FrontierPlot.Refresh();
            return;
        }

        var feasibleOther = builds.Where(b => !b.IsParetoOptimal && b.IsFeasible).ToList();
        var warningBuilds = builds.Where(b => !b.IsParetoOptimal && !b.IsFeasible).ToList();
        var pareto = builds.Where(b => b.IsParetoOptimal).OrderBy(b => GetChartX(b, mode)).ToList();

        if (warningBuilds.Count > 0)
        {
            var warnSc = plot.Add.ScatterPoints(
                warningBuilds.Select(b => GetChartX(b, mode)).ToArray(),
                warningBuilds.Select(b => GetChartY(b, mode)).ToArray(),
                Color.FromHex(isDark ? "#9E5B5B" : "#C2410C"));
            warnSc.MarkerSize = 5.5f;
            warnSc.MarkerShape = MarkerShape.OpenTriangleUp;
            warnSc.LegendText = "Warnings";
        }

        if (feasibleOther.Count > 0)
        {
            // Bucket non-frontier feasible builds into High Clear (>= 65) vs Standard Clear so clear pops visually!
            var highClear = feasibleOther.Where(b => b.ClearScore >= 65).ToList();
            var lowClear = feasibleOther.Where(b => b.ClearScore < 65).ToList();
            if (lowClear.Count > 0)
            {
                var scLow = plot.Add.ScatterPoints(
                    lowClear.Select(b => GetChartX(b, mode)).ToArray(),
                    lowClear.Select(b => GetChartY(b, mode)).ToArray(),
                    Color.FromHex(isDark ? "#4A5568" : "#94A3B8"));
                scLow.MarkerSize = 5.5f;
                scLow.LegendText = "Standard";
            }
            if (highClear.Count > 0)
            {
                var scHigh = plot.Add.ScatterPoints(
                    highClear.Select(b => GetChartX(b, mode)).ToArray(),
                    highClear.Select(b => GetChartY(b, mode)).ToArray(),
                    Color.FromHex(isDark ? "#5E9EA0" : "#0F766E"));
                scHigh.MarkerSize = 7.5f;
                scHigh.LegendText = "High Clear";
            }
        }

        if (pareto.Count > 0)
        {
            var line = plot.Add.Scatter(
                pareto.Select(b => GetChartX(b, mode)).ToArray(),
                pareto.Select(b => GetChartY(b, mode)).ToArray(),
                Color.FromHex(isDark ? "#EAE2D2" : "#20242E"));
            line.LineWidth = 2.2f;
            line.MarkerSize = 9.5f;
            line.LegendText = "Best Value";
        }

        if (vm.SelectedBuild is not null)
        {
            var sel = plot.Add.ScatterPoints(
                new double[] { GetChartX(vm.SelectedBuild, mode) },
                new double[] { GetChartY(vm.SelectedBuild, mode) },
                Color.FromHex(isDark ? "#6CD4CE" : "#0284C7"));
            sel.MarkerShape = MarkerShape.OpenCircle;
            sel.MarkerSize = 14f;
            sel.MarkerLineWidth = 2.5f;
            sel.LegendText = TruncateLegend(vm.SelectedBuild.SkillName, 20);
        }

        // Place a single compact horizontal legend outside the plot area so it NEVER overlaps scatter dots or stacks
        ShowSingleBottomLegend(plot, ref _frontierLegendPanel);
        plot.Axes.AutoScale();

        var lim = plot.Axes.GetLimits();
        double padX = Math.Max(0.15, (lim.Right - lim.Left) * 0.08);
        double padY = Math.Max(mode == FrontierAxisMode.ChillMapper ? 5.0 : 0.20, (lim.Top - lim.Bottom) * 0.10);
        double xMin = mode == FrontierAxisMode.ScalingVsDpsPerChaos ? Math.Max(0.0, lim.Left - padX) : lim.Left - padX;
        double xMax = lim.Right + padX;
        double yMin = lim.Bottom - padY;
        double yMax = lim.Top + padY;
        _defaultLimits = new AxisLimits(xMin, xMax, yMin, yMax);

        plot.Axes.SetLimits(preserveViewport ? prevLimits : _defaultLimits.Value);
        FrontierPlot.Refresh();
    }

    private static double GetOptChartX(double chaosCost) =>
        Math.Log10(Math.Max(1.0, chaosCost + 1.0));

    private static double GetOptChartY(double dps) =>
        Math.Log10(Math.Max(1000.0, dps));

    private Pixel ToOptPlotPixel(Avalonia.Point pos)
    {
        var fig = OptimizerFrontierPlot.Plot.LastRender.FigureRect;
        double boundsW = OptimizerFrontierPlot.Bounds.Width;
        double boundsH = OptimizerFrontierPlot.Bounds.Height;
        if (fig.Width > 0 && fig.Height > 0 && boundsW > 0 && boundsH > 0)
        {
            return new Pixel(
                (float)(pos.X * (fig.Width / boundsW)),
                (float)(pos.Y * (fig.Height / boundsH)));
        }
        double renderScale = VisualRoot?.RenderScaling ?? 1.0;
        return new Pixel((float)(pos.X * renderScale), (float)(pos.Y * renderScale));
    }

    private void OnOptPlotPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        FocusManager?.ClearFocus();
        if (DataContext is not MainViewModel vm) return;
        var sugs = vm.OptimizerSuggestions;
        if (sugs.Count == 0) return;

        var coords = OptimizerFrontierPlot.Plot.GetCoordinates(ToOptPlotPixel(e.GetPosition(OptimizerFrontierPlot)));
        var limits = OptimizerFrontierPlot.Plot.Axes.GetLimits();
        double xSpan = Math.Max(1e-6, limits.Right - limits.Left);
        double ySpan = Math.Max(1e-6, limits.Top - limits.Bottom);

        BuildPerturbation? nearest = null;
        double bestDist = double.MaxValue;
        foreach (var s in sugs)
        {
            double dx = (GetOptChartX(s.ChaosCost) - coords.X) / xSpan;
            double dy = (GetOptChartY(s.NewDps) - coords.Y) / ySpan;
            double d = dx * dx + dy * dy;
            if (d < bestDist)
            {
                bestDist = d;
                nearest = s;
            }
        }
        if (nearest is not null && bestDist < 0.08 * 0.08)
        {
            if (!vm.FilteredOptimizerSuggestions.Contains(nearest))
                vm.SetOptFilterModeCommand.Execute("All");
            vm.SelectedOptimizerSuggestion = nearest;
        }
    }

    private void StyleOptPlotForTheme(bool isDark)
    {
        var plot = OptimizerFrontierPlot.Plot;
        if (isDark)
        {
            plot.FigureBackground.Color = Color.FromHex("#161920");
            plot.DataBackground.Color = Color.FromHex("#12151B");
            plot.Axes.Color(Color.FromHex("#939CAE"));
            plot.Grid.MajorLineColor = Color.FromHex("#222733");
            plot.Legend.BackgroundColor = Color.FromHex("#1B1F28");
            plot.Legend.OutlineColor = Color.FromHex("#2D3443");
            plot.Legend.FontColor = Color.FromHex("#ECEEF2");
        }
        else
        {
            plot.FigureBackground.Color = Color.FromHex("#FFFFFF");
            plot.DataBackground.Color = Color.FromHex("#F6F7F9");
            plot.Axes.Color(Color.FromHex("#3F4858"));
            plot.Grid.MajorLineColor = Color.FromHex("#E2E6EE");
            plot.Legend.BackgroundColor = Color.FromHex("#FFFFFF");
            plot.Legend.OutlineColor = Color.FromHex("#D5DBE5");
            plot.Legend.FontColor = Color.FromHex("#1A1E26");
        }
        plot.Axes.Left.Label.FontSize = 11.5f;
        plot.Axes.Bottom.Label.FontSize = 11.5f;
        plot.Legend.FontSize = 10.0f;
        plot.Legend.OutlineWidth = 0;
        plot.Legend.ShadowColor = Colors.Transparent;
        plot.Legend.BackgroundColor = Colors.Transparent;
    }

    private void UpdateOptimizerFrontierPlot(bool resetLimits)
    {
        if (DataContext is not MainViewModel vm) return;
        var plot = OptimizerFrontierPlot.Plot;
        plot.Clear();
        bool isDark = vm.IsDarkTheme;
        StyleOptPlotForTheme(isDark);

        plot.XLabel("Upgrade Cost (log)");
        plot.YLabel("PoB Full DPS");
        plot.Axes.Bottom.SetTicks(
            [0.0, 1.04, 1.71, 2.30, 3.00, 3.70, 4.30],
            ["Free", "10c", "50c", "200c", "1k c", "5k c", "20k c"]);
        plot.Axes.Left.SetTicks(
            [4.0, 4.7, 5.3, 6.0, 6.7, 7.3, 8.0],
            ["10k", "50k", "200k", "1M", "5M", "20M", "100M"]);

        var baseEv = vm.OptBaselineEval;
        var sugs = vm.OptimizerSuggestions;
        if (baseEv is null || baseEv.CombinedDps <= 0 || sugs.Count == 0)
        {
            ClearExternalLegend(plot, ref _optLegendPanel);
            plot.HideLegend();
            plot.Axes.SetLimits(-0.2, 3.5, 4.5, 7.5);
            string msg = baseEv is { CombinedDps: > 0 }
                ? "Unlock slots above and click Optimize Build to plot Best Value upgrades"
                : "Import a PoB build or click Refine on any build in Build Finder";
            var hint = plot.Add.Text(msg, 1.65, 6.0);
            hint.LabelAlignment = Alignment.MiddleCenter;
            hint.LabelFontSize = 11.5f;
            hint.LabelFontColor = isDark ? Color.FromHex("#8590A3") : Color.FromHex("#64748B");
            OptimizerFrontierPlot.Refresh();
            return;
        }

        double baseX = GetOptChartX(0.0);
        double baseY = GetOptChartY(baseEv.CombinedDps);

        var safeOther = sugs.Where(s => !s.IsParetoOptimal && !s.NeedsRebalance).ToList();
        var rebalanceOther = sugs.Where(s => !s.IsParetoOptimal && s.NeedsRebalance).ToList();
        var pareto = sugs.Where(s => s.IsParetoOptimal)
            .OrderBy(s => GetOptChartX(s.ChaosCost))
            .ThenBy(s => s.NewDps)
            .ToList();

        if (rebalanceOther.Count > 0)
        {
            var rbSc = plot.Add.ScatterPoints(
                rebalanceOther.Select(s => GetOptChartX(s.ChaosCost)).ToArray(),
                rebalanceOther.Select(s => GetOptChartY(s.NewDps)).ToArray(),
                Color.FromHex(isDark ? "#D97706" : "#B45309"));
            rbSc.MarkerSize = 6.5f;
            rbSc.MarkerShape = MarkerShape.OpenTriangleUp;
            rbSc.LegendText = "Rebalance";
        }

        if (safeOther.Count > 0)
        {
            var safeSc = plot.Add.ScatterPoints(
                safeOther.Select(s => GetOptChartX(s.ChaosCost)).ToArray(),
                safeOther.Select(s => GetOptChartY(s.NewDps)).ToArray(),
                Color.FromHex(isDark ? "#5E9EA0" : "#0F766E"));
            safeSc.MarkerSize = 7.0f;
            safeSc.LegendText = "Safe";
        }

        if (pareto.Count > 0)
        {
            var px = new List<double> { baseX };
            var py = new List<double> { baseY };
            foreach (var p in pareto)
            {
                px.Add(GetOptChartX(p.ChaosCost));
                py.Add(GetOptChartY(p.NewDps));
            }
            var line = plot.Add.Scatter(px.ToArray(), py.ToArray(), Color.FromHex(isDark ? "#F5C451" : "#B45309"));
            line.LineWidth = 2.2f;
            line.MarkerSize = 9.0f;
            line.LegendText = "Best Value";
        }

        // Baseline marker (Cyan Diamond at Free / 0c)
        var basePt = plot.Add.ScatterPoints(
            new double[] { baseX },
            new double[] { baseY },
            Color.FromHex(isDark ? "#38BDF8" : "#0284C7"));
        basePt.MarkerShape = MarkerShape.FilledDiamond;
        basePt.MarkerSize = 11.5f;
        basePt.LegendText = "Baseline";

        if (vm.SelectedOptimizerSuggestion is { } sel)
        {
            var ring = plot.Add.ScatterPoints(
                new double[] { GetOptChartX(sel.ChaosCost) },
                new double[] { GetOptChartY(sel.NewDps) },
                Color.FromHex(isDark ? "#6CD4CE" : "#0284C7"));
            ring.MarkerShape = MarkerShape.OpenCircle;
            ring.MarkerSize = 14.5f;
            ring.MarkerLineWidth = 2.5f;
            ring.LegendText = $"{sel.DeltaDpsDisplay} ({sel.CostDisplay})";
        }

        ShowSingleBottomLegend(plot, ref _optLegendPanel);
        plot.Axes.AutoScale();
        var lim = plot.Axes.GetLimits();
        double padX = Math.Max(0.25, (lim.Right - lim.Left) * 0.10);
        double padY = Math.Max(0.08, (lim.Top - lim.Bottom) * 0.14);
        plot.Axes.SetLimits(Math.Min(-0.15, lim.Left - padX), lim.Right + padX, lim.Bottom - padY, lim.Top + padY);
        OptimizerFrontierPlot.Refresh();
    }
}
