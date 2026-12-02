using System.Net;
using System.Text.Json;

namespace PoESlotOptimizer.Core.Services;

public sealed record UpdateCheckResult(
    bool CheckedSuccessfully,
    bool UpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseUrl,
    string StatusText);

/// <summary>
/// Lightweight, zero-nag GitHub Releases update checker for PoE Drafter.
/// Silently tolerates offline mode, rate limits, or private/unpublished repos without popups.
/// </summary>
public static class UpdateCheckerService
{
    public const string RepoUrl = "https://github.com/poe-drafter/poe-drafter";
    public const string ReleasesPageUrl = "https://github.com/poe-drafter/poe-drafter/releases";
    public const string IssuesUrl = "https://github.com/poe-drafter/poe-drafter/issues";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/poe-drafter/poe-drafter/releases/latest";

    private static readonly HttpClient SharedHttp = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    static UpdateCheckerService()
    {
        SharedHttp.DefaultRequestHeaders.UserAgent.ParseAdd("PoEDrafter/0.36.0");
        SharedHttp.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public static string NormalizeVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "0.0.0";
        string s = raw.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            s = s[1..];
        return s.Trim();
    }

    /// <summary>
    /// Compares semantic versions (Major.Minor.Patch, with optional -prerelease suffix).
    /// Returns true strictly when <paramref name="latestTag"/> is newer than <paramref name="currentVersion"/>.
    /// </summary>
    public static bool IsNewerVersion(string? currentVersion, string? latestTag)
    {
        if (!TryParseSemVer(currentVersion, out var curMaj, out var curMin, out var curPat, out bool curPre))
            return false;
        if (!TryParseSemVer(latestTag, out var latMaj, out var latMin, out var latPat, out bool latPre))
            return false;

        if (latMaj != curMaj) return latMaj > curMaj;
        if (latMin != curMin) return latMin > curMin;
        if (latPat != curPat) return latPat > curPat;
        // Stable release is newer than a pre-release of the same Major.Minor.Patch
        return curPre && !latPre;
    }

    private static bool TryParseSemVer(string? raw, out int major, out int minor, out int patch, out bool isPrerelease)
    {
        major = minor = patch = 0;
        isPrerelease = false;
        string clean = NormalizeVersion(raw);
        if (string.IsNullOrWhiteSpace(clean)) return false;

        int dash = clean.IndexOf('-');
        if (dash >= 0)
        {
            isPrerelease = true;
            clean = clean[..dash];
        }
        int plus = clean.IndexOf('+');
        if (plus >= 0)
            clean = clean[..plus];

        string[] parts = clean.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        if (!int.TryParse(parts[0], out major)) return false;
        if (!int.TryParse(parts[1], out minor)) return false;
        if (parts.Length >= 3 && !int.TryParse(parts[2], out patch)) return false;
        return major >= 0 && minor >= 0 && patch >= 0;
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        HttpClient? httpClient = null,
        CancellationToken ct = default)
    {
        string curClean = NormalizeVersion(currentVersion);
        var client = httpClient ?? SharedHttp;
        try
        {
            using var resp = await client.GetAsync(LatestReleaseApiUrl, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(
                    CheckedSuccessfully: true,
                    UpdateAvailable: false,
                    CurrentVersion: curClean,
                    LatestVersion: curClean,
                    ReleaseUrl: ReleasesPageUrl,
                    StatusText: $"Up to date (v{curClean})");
            }
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    CheckedSuccessfully: false,
                    UpdateAvailable: false,
                    CurrentVersion: curClean,
                    LatestVersion: curClean,
                    ReleaseUrl: ReleasesPageUrl,
                    StatusText: "Could not check for updates right now");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tp) ? tp.GetString() ?? "" : "";
            string htmlUrl = root.TryGetProperty("html_url", out var up) ? up.GetString() ?? "" : "";
            if (!htmlUrl.StartsWith(RepoUrl, StringComparison.OrdinalIgnoreCase))
                htmlUrl = ReleasesPageUrl;

            string latestClean = NormalizeVersion(tag);
            bool newer = IsNewerVersion(curClean, latestClean);

            return new UpdateCheckResult(
                CheckedSuccessfully: true,
                UpdateAvailable: newer,
                CurrentVersion: curClean,
                LatestVersion: string.IsNullOrWhiteSpace(latestClean) ? curClean : latestClean,
                ReleaseUrl: htmlUrl,
                StatusText: newer
                    ? $"Update available: v{latestClean}"
                    : $"Up to date (v{curClean})");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return new UpdateCheckResult(
                CheckedSuccessfully: false,
                UpdateAvailable: false,
                CurrentVersion: curClean,
                LatestVersion: curClean,
                ReleaseUrl: ReleasesPageUrl,
                StatusText: "Offline — unable to check for updates");
        }
    }
}
