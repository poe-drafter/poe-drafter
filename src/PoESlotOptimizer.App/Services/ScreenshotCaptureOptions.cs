using System.Globalization;

namespace PoESlotOptimizer.App.Services;

/// <summary>
/// CLI options for automated release screenshot and storyboard demo GIF capture:
///   PoEDrafter.exe --screenshot docs/screenshot-build-finder.png --screenshot-draft [--screenshot-theme dark|light]
///   PoEDrafter.exe --demo-frames tmp/demo-frames [--screenshot-theme dark] [--screenshot-width 1280] [--screenshot-height 800] [--screenshot-scale 1.0]
/// </summary>
public sealed record ScreenshotCaptureOptions(
    string OutputPath,
    bool RunDraft = false,
    int MaxSkills = 0,
    string? ThemeMode = null,
    double Width = 1440,
    double Height = 900,
    double Scale = 1.25,
    string? DemoFramesDir = null)
{
    public bool IsDemoStoryboard => !string.IsNullOrWhiteSpace(DemoFramesDir);

    public static ScreenshotCaptureOptions? TryParse(string[]? args)
    {
        if (args is null || args.Length == 0) return null;

        string? outputPath = null;
        string? demoFramesDir = null;
        bool runDraft = false;
        int maxSkills = 0;
        string? themeMode = null;
        double width = 1440;
        double height = 900;
        double scale = 1.25;
        bool widthSpecified = false;
        bool heightSpecified = false;
        bool scaleSpecified = false;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg.Equals("--screenshot", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                outputPath = args[++i];
            }
            else if (arg.StartsWith("--screenshot=", StringComparison.OrdinalIgnoreCase))
            {
                outputPath = arg["--screenshot=".Length..];
            }
            else if (arg.Equals("--demo-frames", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                demoFramesDir = args[++i];
            }
            else if (arg.StartsWith("--demo-frames=", StringComparison.OrdinalIgnoreCase))
            {
                demoFramesDir = arg["--demo-frames=".Length..];
            }
            else if (arg.Equals("--screenshot-draft", StringComparison.OrdinalIgnoreCase))
            {
                runDraft = true;
            }
            else if (arg.Equals("--screenshot-skills", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length
                && int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int sk) && sk > 0)
            {
                maxSkills = sk;
            }
            else if (arg.Equals("--screenshot-theme", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                string t = args[++i].Trim();
                if (t.Equals("light", StringComparison.OrdinalIgnoreCase)) themeMode = "Light";
                else if (t.Equals("dark", StringComparison.OrdinalIgnoreCase)) themeMode = "Dark";
            }
            else if (arg.Equals("--screenshot-width", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length
                && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out double w) && w >= 960)
            {
                width = Math.Clamp(w, 960, 3840);
                widthSpecified = true;
            }
            else if (arg.Equals("--screenshot-height", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length
                && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out double h) && h >= 640)
            {
                height = Math.Clamp(h, 640, 2160);
                heightSpecified = true;
            }
            else if (arg.Equals("--screenshot-scale", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length
                && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out double s) && s >= 0.5)
            {
                scale = Math.Clamp(s, 0.5, 2.5);
                scaleSpecified = true;
            }
        }

        if (string.IsNullOrWhiteSpace(outputPath) && string.IsNullOrWhiteSpace(demoFramesDir))
            return null;

        // Clean 1440x900 @ 1.0x default for crisp, zero-clipping demo GIFs unless overridden
        if (!string.IsNullOrWhiteSpace(demoFramesDir))
        {
            if (!widthSpecified) width = 1440;
            if (!heightSpecified) height = 900;
            if (!scaleSpecified) scale = 1.0;
        }

        return new ScreenshotCaptureOptions(
            OutputPath: string.IsNullOrWhiteSpace(outputPath) ? "" : Path.GetFullPath(outputPath),
            RunDraft: runDraft,
            MaxSkills: maxSkills,
            ThemeMode: themeMode,
            Width: width,
            Height: height,
            Scale: scale,
            DemoFramesDir: string.IsNullOrWhiteSpace(demoFramesDir) ? null : Path.GetFullPath(demoFramesDir));
    }
}
