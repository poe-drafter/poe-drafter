using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using PoESlotOptimizer.App.Services;
using PoESlotOptimizer.App.ViewModels;
using PoESlotOptimizer.App.Views;

namespace PoESlotOptimizer.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var prefs = UiPreferences.Load();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var screenshotOpts = ScreenshotCaptureOptions.TryParse(desktop.Args);
            ApplyThemeVariant(screenshotOpts?.ThemeMode ?? prefs.ThemeMode);

            var vm = new MainViewModel(prefs: prefs);
            var win = new MainWindow
            {
                DataContext = vm,
                ScreenshotOptions = screenshotOpts
            };
            desktop.MainWindow = win;
            desktop.ShutdownRequested += (_, _) => vm.Dispose();
        }
        else
        {
            ApplyThemeVariant(prefs.ThemeMode);
        }

        base.OnFrameworkInitializationCompleted();
    }

    public static void ApplyThemeVariant(string mode)
    {
        if (Current is null) return;
        Current.RequestedThemeVariant = mode switch
        {
            "Light" => ThemeVariant.Light,
            "System" => ThemeVariant.Default,
            _ => ThemeVariant.Dark
        };
    }
}
