using System.Net;
using System.Text.Json;
using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Economy;

/// <summary>
/// Polite, strictly rate-limited client for poe.ninja's PoE 1 economy APIs (/poe1/api/...).
/// Fetches an entire league's economy in ~7 sequential HTTP requests with mandatory spacing,
/// Retry-After / exponential backoff on 429, and local cooldown enforcement.
/// </summary>
public sealed class PoeNinjaClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly TimeSpan _requestSpacing;
    private readonly TimeSpan _minRefreshCooldown;

    private static readonly (string Category, bool IsGem)[] ItemCategories =
    [
        ("UniqueWeapon", false),
        ("UniqueArmour", false),
        ("UniqueAccessory", false),
        ("UniqueFlask", false),
        ("UniqueJewel", false),
        ("SkillGem", true)
    ];

    public PoeNinjaClient(
        HttpClient? httpClient = null,
        TimeSpan? requestSpacing = null,
        TimeSpan? minRefreshCooldown = null)
    {
        _http = httpClient ?? new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10)
        })
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("PoEDrafter/0.36.0 (+desktop-personal-tool)");
        }
        _requestSpacing = requestSpacing ?? TimeSpan.FromMilliseconds(1250);
        _minRefreshCooldown = minRefreshCooldown ?? TimeSpan.FromMinutes(45);
    }

    public TimeSpan MinRefreshCooldown => _minRefreshCooldown;

    /// <summary>
    /// Checks whether a live refresh is permitted given the last snapshot timestamp.
    /// </summary>
    public (bool Allowed, TimeSpan Remaining) CanRefresh(DateTime? lastFetchedUtc, bool force = false)
    {
        if (force || lastFetchedUtc is null) return (true, TimeSpan.Zero);
        var elapsed = DateTime.UtcNow - lastFetchedUtc.Value;
        if (elapsed >= _minRefreshCooldown) return (true, TimeSpan.Zero);
        return (false, _minRefreshCooldown - elapsed);
    }

    /// <summary>
    /// Discovers currently active PoE 1 economy leagues from poe.ninja's index-state endpoint.
    /// </summary>
    public async Task<List<string>> FetchActiveLeaguesAsync(CancellationToken ct = default)
    {
        var leagues = new List<string>();
        try
        {
            using var resp = await SendWithBackoffAsync("https://poe.ninja/poe1/api/data/index-state", ct);
            if (resp.IsSuccessStatusCode)
            {
                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (doc.RootElement.TryGetProperty("economyLeagues", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        if (el.TryGetProperty("name", out var nameProp))
                        {
                            var name = nameProp.GetString();
                            if (!string.IsNullOrWhiteSpace(name))
                                leagues.Add(name);
                        }
                    }
                }
            }
        }
        catch
        {
            // Fallback below
        }

        if (leagues.Count == 0)
            leagues.AddRange(["Covens", "Hardcore Covens", "Standard", "Hardcore"]);

        return leagues;
    }

    /// <summary>
    /// Fetches a complete league snapshot (Divine rate + all uniques + skill gems) sequentially
    /// with polite spacing between requests.
    /// </summary>
    public async Task<EconomySnapshot> FetchSnapshotAsync(
        string league,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var snapshot = new EconomySnapshot
        {
            League = league,
            FetchedAtUtc = DateTime.UtcNow,
            DivineChaosRate = 150.0
        };

        string encLeague = Uri.EscapeDataString(league);

        // 1. Fetch Currency exchange overview for exact Divine Orb -> Chaos rate
        int totalSteps = ItemCategories.Length + 1;
        progress?.Report($"[{(int)Math.Round(100.0 / totalSteps * 0.5)}%] Fetching {league} currency rates (1/{totalSteps})...");
        string currUrl = $"https://poe.ninja/poe1/api/economy/exchange/current/overview?league={encLeague}&type=Currency";
        using (var resp = await SendWithBackoffAsync(currUrl, ct))
        {
            resp.EnsureSuccessStatusCode();
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("lines", out var lines) && lines.ValueKind == JsonValueKind.Array)
            {
                foreach (var line in lines.EnumerateArray())
                {
                    string? id = GetStringOrNull(line, "id");
                    if (string.Equals(id, "divine", StringComparison.OrdinalIgnoreCase))
                    {
                        double rate = GetDouble(line, "primaryValue");
                        if (rate > 1.0)
                        {
                            snapshot.DivineChaosRate = Math.Round(rate, 1);
                            break;
                        }
                    }
                }
            }
        }

        // 2. Fetch each item category sequentially with polite delay
        for (int i = 0; i < ItemCategories.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (_requestSpacing > TimeSpan.Zero)
                await Task.Delay(_requestSpacing, ct);

            var (category, isGem) = ItemCategories[i];
            int stepNum = i + 2;
            int pct = (int)Math.Round((i + 1) * 100.0 / totalSteps);
            string friendly = category switch
            {
                "UniqueWeapon" => "Unique Weapons",
                "UniqueArmour" => "Unique Armour",
                "UniqueAccessory" => "Unique Accessories",
                "UniqueFlask" => "Unique Flasks",
                "UniqueJewel" => "Unique Jewels",
                "SkillGem" => "Skill Gems",
                _ => category
            };
            progress?.Report($"[{pct}%] Fetching {friendly} ({stepNum}/{totalSteps})...");

            string url = $"https://poe.ninja/poe1/api/economy/stash/current/item/overview?league={encLeague}&type={category}";
            using var resp = await SendWithBackoffAsync(url, ct);
            if (!resp.IsSuccessStatusCode) continue;

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("lines", out var lines) || lines.ValueKind != JsonValueKind.Array)
                continue;

            var sixLinkChaosByName = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            foreach (var line in lines.EnumerateArray())
            {
                string? name = GetStringOrNull(line, "name");
                if (string.IsNullOrWhiteSpace(name)) continue;

                // Skip Foulborn / Relic / Demigod cosmetic-or-legacy race variants
                if (!isGem && (name.StartsWith("Foulborn ", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("Demigod's ", StringComparison.OrdinalIgnoreCase)))
                    continue;

                // For uniques, record 6L prices separately and keep unlinked (<5L) as the base entry!
                int? links = GetNullableInt(line, "links");
                if (!isGem && links.HasValue && links.Value >= 5)
                {
                    if (links.Value == 6)
                    {
                        double sixVal = GetDouble(line, "chaosValue");
                        if (sixVal > 0 && (!sixLinkChaosByName.TryGetValue(name, out var prev6) || sixVal < prev6))
                            sixLinkChaosByName[name] = Math.Round(sixVal, 1);
                    }
                    continue;
                }

                // For gems, prefer uncorrupted level <= 20 (or lv <= 5 awakened) clean entries
                if (isGem)
                {
                    bool corrupted = GetBool(line, "corrupted");
                    int gemLevel = GetNullableInt(line, "gemLevel") ?? 1;
                    bool isAwakened = name.StartsWith("Awakened ", StringComparison.OrdinalIgnoreCase);
                    if (corrupted) continue;
                    if (isAwakened && gemLevel > 5) continue;
                    if (!isAwakened && gemLevel > 20) continue;
                }

                double chaosVal = GetDouble(line, "chaosValue");
                if (chaosVal <= 0) continue;

                double divVal = GetDouble(line, "divineValue");
                if (divVal <= 0) divVal = chaosVal / snapshot.DivineChaosRate;
                int count = GetNullableInt(line, "listingCount") ?? 0;
                string baseType = GetStringOrNull(line, "baseType") ?? "";

                double sparkChange = 0.0;
                if (line.TryGetProperty("sparkline", out var sp) && sp.ValueKind == JsonValueKind.Object)
                    sparkChange = GetDouble(sp, "totalChange");

                var entry = new PriceEntry
                {
                    Name = name,
                    Category = category,
                    BaseType = baseType,
                    ChaosValue = Math.Max(0.5, Math.Round(chaosVal, 1)),
                    DivineValue = Math.Round(divVal, 3),
                    ListingCount = count,
                    SparklineChangePct = Math.Round(sparkChange, 1)
                };

                var targetDict = isGem ? snapshot.GemPrices : snapshot.UniquePrices;
                // Keep the cheaper liquid unlinked base entry if multiple variants share a name
                if (!targetDict.TryGetValue(name, out var existing) || entry.ChaosValue < existing.ChaosValue)
                    targetDict[name] = entry;
            }

            // Attach live 6-link prices onto base unique entries
            if (!isGem && sixLinkChaosByName.Count > 0)
            {
                foreach (var (uName, sixChaos) in sixLinkChaosByName)
                {
                    if (snapshot.UniquePrices.TryGetValue(uName, out var baseEntry))
                        baseEntry.SixLinkChaosValue = sixChaos;
                }
            }
        }

        snapshot.TotalItems = snapshot.UniquePrices.Count + snapshot.GemPrices.Count;
        return snapshot;
    }

    private static string? GetStringOrNull(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static double GetDouble(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : 0.0;

    private static int? GetNullableInt(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : null;

    private static bool GetBool(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var p) && (p.ValueKind == JsonValueKind.True || p.ValueKind == JsonValueKind.False) && p.GetBoolean();

    private async Task<HttpResponseMessage> SendWithBackoffAsync(string url, CancellationToken ct)
    {
        const int maxRetries = 4;
        for (int attempt = 0; attempt <= maxRetries; attempt++)
        {
            var resp = await _http.GetAsync(url, ct);
            if (resp.StatusCode != HttpStatusCode.TooManyRequests && resp.StatusCode != HttpStatusCode.ServiceUnavailable)
                return resp;

            if (attempt == maxRetries) return resp;

            TimeSpan delay = TimeSpan.FromSeconds(Math.Pow(2, attempt + 1));
            if (resp.Headers.RetryAfter?.Delta is TimeSpan retryDelta && retryDelta > TimeSpan.Zero)
                delay = retryDelta > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : retryDelta;

            resp.Dispose();
            await Task.Delay(delay, ct);
        }

        throw new HttpRequestException($"Failed to fetch {url} after retries.");
    }

    public void Dispose() => _http.Dispose();
}
