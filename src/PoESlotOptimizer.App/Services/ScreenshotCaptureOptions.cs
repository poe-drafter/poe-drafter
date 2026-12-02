using System.Globalization;

namespace PoESlotOptimizer.App.Services;

/// <summary>
/// CLI options for headless/automated release screenshot capture:
///   PoEDrafter.exe --screenshot docs/screenshot-build-finder.png --screenshot-draft [--screenshot-skills 415] [--screenshot-theme dark|light] [--screenshot-width 1440] [--screenshot-height 900] [--screenshot-scale 1.25]
/// </summary>
public sealed record ScreenshotCaptureOptions(
    string OutputPath,
    bool RunDraft = false,
    int MaxSkills = 0,
    string? ThemeMode = null,
    double Width = 1440,
    double Height = 900,
    double Scale = 1.25)
{
    public static ScreenshotCaptureOptions? TryParse(string[]? args)
    {
        if (args is null || args.Length == 0) return null;

        string? outputPath = null;
        bool runDraft = false;
        int maxSkills = 0;
        string? themeMode = null;
        double width = 1440;
        double height = 900;
        double scale = 1.25;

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
            }
            else if (arg.Equals("--screenshot-height", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length
                && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out double h) && h >= 640)
            {
                height = Math.Clamp(h, 640, 2160);
            }
            else if (arg.Equals("--screenshot-scale", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length
                && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out double s) && s >= 0.5)
            {
                scale = Math.Clamp(s, 0.5, 2.5);
            }
        }

        if (string.IsNullOrWhiteSpace(outputPath)) return null;
        return new ScreenshotCaptureOptions(
            OutputPath: Path.GetFullPath(outputPath),
            RunDraft: runDraft,
            MaxSkills: maxSkills,
            ThemeMode: themeMode,
            Width: width,
            Height: height,
            Scale: scale);
    }
}
