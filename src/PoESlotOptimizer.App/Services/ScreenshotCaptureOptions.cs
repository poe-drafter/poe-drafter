using System.Globalization;

namespace PoESlotOptimizer.App.Services;

/// <summary>
/// CLI options for automated release screenshot and continuous 20 FPS live video/GIF capture:
///   PoEDrafter.exe --screenshot docs/screenshot-build-finder.png --screenshot-draft [--screenshot-theme dark|light]
///   PoEDrafter.exe --record-demo tmp/demo.mp4 [--screenshot-theme dark] [--screenshot-width 1360] [--screenshot-height 860] [--demo-fps 20]
/// </summary>
public sealed record ScreenshotCaptureOptions(
    string OutputPath,
    bool RunDraft = false,
    int MaxSkills = 0,
    string? ThemeMode = null,
    double Width = 1440,
    double Height = 900,
    double Scale = 1.25,
    string? RecordVideoPath = null,
    int Fps = 20)
{
    public bool IsLiveVideoDemo => !string.IsNullOrWhiteSpace(RecordVideoPath);

    public static ScreenshotCaptureOptions? TryParse(string[]? args)
    {
        if (args is null || args.Length == 0) return null;

        string? outputPath = null;
        string? recordVideoPath = null;
        bool runDraft = false;
        int maxSkills = 0;
        string? themeMode = null;
        double width = 1440;
        double height = 900;
        double scale = 1.25;
        int fps = 20;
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
            else if (arg.Equals("--record-demo", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                recordVideoPath = args[++i];
            }
            else if (arg.StartsWith("--record-demo=", StringComparison.OrdinalIgnoreCase))
            {
                recordVideoPath = arg["--record-demo=".Length..];
            }
            else if (arg.Equals("--demo-fps", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length
                && int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int f) && f >= 5)
            {
                fps = Math.Clamp(f, 5, 30);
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

        if (string.IsNullOrWhiteSpace(outputPath) && string.IsNullOrWhiteSpace(recordVideoPath))
            return null;

        // Default live demo recording uses the app's natural 1360x860 desktop size @ 1.0x
        if (!string.IsNullOrWhiteSpace(recordVideoPath))
        {
            if (!widthSpecified) width = 1360;
            if (!heightSpecified) height = 860;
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
            RecordVideoPath: string.IsNullOrWhiteSpace(recordVideoPath) ? null : Path.GetFullPath(recordVideoPath),
            Fps: fps);
    }
}
