using System.Runtime.InteropServices;
using System.Text;
using Avalonia;

namespace PoESlotOptimizer.App;

internal static class Program
{
    public static string CrashLogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PoEDrafter",
        "crash.log");

    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                WriteCrashLog("AppDomain.UnhandledException", ex);
            else
                WriteCrashText("AppDomain.UnhandledException", e.ExceptionObject?.ToString() ?? "Unknown fatal error");
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            WriteCrashLog("TaskScheduler.UnobservedTaskException", e.Exception);
            e.SetObserved();
        };

        try
        {
            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            string logPath = WriteCrashLog("Main", ex);
            TryShowNativeCrashDialog(ex, logPath);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static string WriteCrashLog(string source, Exception ex)
        => WriteCrashText(source, ex.ToString());

    private static string WriteCrashText(string source, string details)
    {
        string path = CrashLogPath;
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var sb = new StringBuilder();
            sb.AppendLine("========================================================================");
            sb.AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss zzz}] PoE Drafter Crash ({source})");
            sb.AppendLine($"OS: {Environment.OSVersion} | .NET: {Environment.Version} | 64-bit: {Environment.Is64BitProcess}");
            sb.AppendLine($"BaseDir: {AppContext.BaseDirectory}");
            sb.AppendLine(details);
            sb.AppendLine();
            File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
        catch
        {
            // Never throw from crash logger
        }
        return path;
    }

    private static void TryShowNativeCrashDialog(Exception ex, string logPath)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            string msg = $"PoE Drafter encountered an unexpected error and needs to close.\n\n"
                + $"{ex.GetType().Name}: {ex.Message}\n\n"
                + $"Full diagnostic details were saved to:\n{logPath}";
            MessageBoxW(IntPtr.Zero, msg, "PoE Drafter — Unexpected Error", 0x00000010u /* MB_ICONERROR */);
        }
        catch
        {
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
