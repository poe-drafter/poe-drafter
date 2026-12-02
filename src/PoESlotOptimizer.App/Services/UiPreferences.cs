using System.Text.Json;

namespace PoESlotOptimizer.App.Services;

public sealed class UiPreferences
{
    public string ThemeMode { get; set; } = "Dark"; // "Dark" | "Light" | "System"
    public double UiScale { get; set; } = 1.0;      // 0.85 .. 1.35
    public string PerformanceProfile { get; set; } = "Auto"; // "Auto" | "Quiet" | "MaxSpeed"
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public bool WindowMaximized { get; set; }

    public static string DataDirectoryPath => AppDataDir;

    /// <summary>
    /// Validates saved window bounds against currently attached monitors so unplugging an external
    /// display never restores the window off-screen. Falls back to 90% of primary working area.
    /// </summary>
    public static (double Width, double Height, int X, int Y, bool UseSavedPosition) ResolveClampedWindowBounds(
        double? savedW,
        double? savedH,
        int? savedX,
        int? savedY,
        double minW,
        double minH,
        IReadOnlyList<(int X, int Y, int Width, int Height, double Scaling)> monitors)
    {
        if (monitors.Count == 0)
            return (Math.Max(minW, 1360), Math.Max(minH, 860), 0, 0, false);

        var primary = monitors[0];
        double primScale = Math.Max(0.5, primary.Scaling);
        double defW = Math.Clamp((primary.Width / primScale) * 0.90, minW, 1840);
        double defH = Math.Clamp((primary.Height / primScale) * 0.90, minH, 1080);

        if (savedW is not > 0 || savedH is not > 0 || savedX is null || savedY is null)
            return (defW, defH, primary.X, primary.Y, false);

        // Find a monitor that visibly contains at least 160 physical pixels of the window's top bar
        foreach (var m in monitors)
        {
            double sc = Math.Max(0.5, m.Scaling);
            int wPx = (int)Math.Round(savedW.Value * sc);
            int hPx = (int)Math.Round(savedH.Value * sc);
            int right = savedX.Value + wPx;
            int bottom = savedY.Value + Math.Min(hPx, 120);

            int overlapX = Math.Min(right, m.X + m.Width) - Math.Max(savedX.Value, m.X);
            int overlapY = Math.Min(bottom, m.Y + m.Height) - Math.Max(savedY.Value, m.Y);
            if (overlapX >= 160 && overlapY >= 40)
            {
                double monDipW = m.Width / sc;
                double monDipH = m.Height / sc;
                double clampedW = Math.Clamp(savedW.Value, minW, Math.Max(minW, monDipW));
                double clampedH = Math.Clamp(savedH.Value, minH, Math.Max(minH, monDipH));
                int maxX = m.X + Math.Max(0, m.Width - (int)Math.Round(clampedW * sc));
                int maxY = m.Y + Math.Max(0, m.Height - (int)Math.Round(clampedH * sc));
                int clampedX = Math.Clamp(savedX.Value, m.X, maxX);
                int clampedY = Math.Clamp(savedY.Value, m.Y, maxY);
                return (clampedW, clampedH, clampedX, clampedY, true);
            }
        }

        // Saved monitor was disconnected -> restore safely onto primary monitor
        double fallbackW = Math.Clamp(savedW.Value, minW, Math.Max(minW, primary.Width / primScale));
        double fallbackH = Math.Clamp(savedH.Value, minH, Math.Max(minH, primary.Height / primScale));
        return (fallbackW, fallbackH, primary.X, primary.Y, false);
    }

    private static string AppDataDir =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PoEDrafter");

    private static string PrefsPath => Path.Combine(AppDataDir, "ui_settings.json");

    private static string LegacyPrefsPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PoESlotOptimizer",
            "ui_settings.json");

    public static UiPreferences Load()
    {
        try
        {
            if (!File.Exists(PrefsPath) && File.Exists(LegacyPrefsPath))
            {
                Directory.CreateDirectory(AppDataDir);
                File.Copy(LegacyPrefsPath, PrefsPath, overwrite: false);
            }
            if (File.Exists(PrefsPath))
            {
                var p = JsonSerializer.Deserialize<UiPreferences>(File.ReadAllText(PrefsPath));
                if (p is not null)
                {
                    p.UiScale = Math.Clamp(p.UiScale, 0.80, 1.40);
                    return p;
                }
            }
        }
        catch { }
        return new UiPreferences();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PrefsPath)!);
            File.WriteAllText(PrefsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
