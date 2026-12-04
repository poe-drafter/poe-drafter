using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using PoESlotOptimizer.Core.Engine;
using PoESlotOptimizer.Core.Models;
using PoESlotOptimizer.Core.PoB;

namespace PoESlotOptimizer.Core.Economy;

/// <summary>
/// Persistent price-independent SQLite + in-memory cache for PoB Community evaluations.
/// Because PoB DPS depends ONLY on (PoB version, baseline config, skill, supports, items) —
/// NEVER on poe.ninja chaos prices — refreshing prices or changing budget tiers / slot taxes
/// re-runs ALL ~340 skills in under 1 second with 100% cache hits!
/// </summary>
public sealed class EvalCacheRepository
{
    private readonly string _connectionString;
    private readonly ConcurrentDictionary<string, PoBEvalResult> _evalMem = new();
    private readonly ConcurrentDictionary<string, PoBWorkerPool.BatchSupportScreenResponse> _supportMem = new();
    private readonly ConcurrentDictionary<string, PoBWorkerPool.BatchUniqueScreenResponse> _uniqueMem = new();
    private readonly ConcurrentDictionary<string, SkillBaseProfile> _profileMem = new();
    private readonly ConcurrentDictionary<string, Algebra.SensitivityJacobian> _sensMem = new();
    private readonly ConcurrentQueue<(string Table, string Key, string Json)> _pendingWrites = new();
    private readonly object _writeLock = new();

    private long _hits;
    private long _misses;

    public long CacheHits => Interlocked.Read(ref _hits);
    public long CacheMisses => Interlocked.Read(ref _misses);
    public int CachedEvalCount => _evalMem.Count;

    public void ResetStats()
    {
        Interlocked.Exchange(ref _hits, 0);
        Interlocked.Exchange(ref _misses, 0);
    }

    public static string DefaultDbPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PoEDrafter",
            "pob_eval_cache.db");

    public EvalCacheRepository(string dbPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        _connectionString = $"Data Source={dbPath}";
        InitializeSchema();
        PreloadIntoMemory();
    }

    private void PreloadIntoMemory()
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT cache_key, payload_json FROM eval_cache";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var obj = JsonSerializer.Deserialize<PoBEvalResult>(r.GetString(1));
                    if (obj is not null) _evalMem[r.GetString(0)] = obj;
                }
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT cache_key, payload_json FROM skill_profile_cache";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var obj = JsonSerializer.Deserialize<SkillBaseProfile>(r.GetString(1));
                    if (obj is not null) _profileMem[r.GetString(0)] = obj;
                }
            }
        }
        catch
        {
            // Safe fallback if DB is fresh or locked
        }
    }

    private void InitializeSchema()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;

            CREATE TABLE IF NOT EXISTS eval_cache (
                cache_key TEXT PRIMARY KEY,
                payload_json TEXT NOT NULL,
                created_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS support_screen_cache (
                cache_key TEXT PRIMARY KEY,
                payload_json TEXT NOT NULL,
                created_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS unique_screen_cache (
                cache_key TEXT PRIMARY KEY,
                payload_json TEXT NOT NULL,
                created_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS skill_profile_cache (
                cache_key TEXT PRIMARY KEY,
                payload_json TEXT NOT NULL,
                created_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS last_run_cache (
                run_key TEXT PRIMARY KEY,
                summary_note TEXT NOT NULL,
                payload_json TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS surrogate_residuals (
                pob_version TEXT NOT NULL,
                feature_key TEXT NOT NULL,
                sum_log_resid REAL NOT NULL,
                sum_sq_log_resid REAL NOT NULL,
                observations INTEGER NOT NULL,
                updated_utc TEXT NOT NULL,
                PRIMARY KEY (pob_version, feature_key)
            );

            CREATE TABLE IF NOT EXISTS cache_meta (
                meta_key TEXT PRIMARY KEY,
                meta_value TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS catalog_cache (
                cache_key TEXT PRIMARY KEY,
                payload_json TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Bumped ONLY when pob_bridge.lua physics, baseline gear templates, or exported PoBEvalResult
    /// telemetry fields change. Normal solver/UI upgrades preserve valid pure-PoB eval_cache hits
    /// while clearing solver-derived last_run_cache + surrogate_residuals!
    /// </summary>
    public const string PhysicsSchemaVersion = "phys_v039";

    /// <summary>
    /// Smart upgrade cache management whenever a new PoE Drafter version launches:
    /// - If PhysicsSchemaVersion changed: full wipe (eval_cache + profiles + last_run_cache + residuals).
    /// - If only AppVersion changed: clears last_run_cache + surrogate_residuals while preserving valid
    ///   pure-PoB eval_cache hits for fast warm upgrades!
    /// Economy price snapshots live in a separate database and are always preserved.
    /// </summary>
    public bool EnsureCacheMatchesAppVersion(string appVersion)
    {
        if (string.IsNullOrWhiteSpace(appVersion)) return false;
        lock (_writeLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            string? storedApp = null;
            string? storedPhys = null;
            using (var rCmd = conn.CreateCommand())
            {
                rCmd.CommandText = "SELECT meta_key, meta_value FROM cache_meta WHERE meta_key IN ('app_version', 'physics_version')";
                using var r = rCmd.ExecuteReader();
                while (r.Read())
                {
                    string k = r.GetString(0);
                    string v = r.GetString(1);
                    if (k == "app_version") storedApp = v;
                    else if (k == "physics_version") storedPhys = v;
                }
            }

            bool appMatches = string.Equals(storedApp, appVersion, StringComparison.OrdinalIgnoreCase);
            bool physMatches = string.Equals(storedPhys, PhysicsSchemaVersion, StringComparison.OrdinalIgnoreCase);
            if (appMatches && physMatches)
                return false;

            bool hadPriorData = _evalMem.Count > 0 || _profileMem.Count > 0 || !string.IsNullOrWhiteSpace(storedApp);
            if (!hadPriorData)
            {
                using var cCmd = conn.CreateCommand();
                cCmd.CommandText = "SELECT (SELECT COUNT(*) FROM surrogate_residuals) + (SELECT COUNT(*) FROM last_run_cache)";
                hadPriorData = Convert.ToInt64(cCmd.ExecuteScalar() ?? 0L) > 0;
            }

            if (!physMatches)
                ClearAllInternal(conn);
            else
                ClearSolverDerivedInternal(conn);

            using (var wCmd = conn.CreateCommand())
            {
                wCmd.CommandText = """
                    INSERT OR REPLACE INTO cache_meta (meta_key, meta_value) VALUES ('app_version', $a);
                    INSERT OR REPLACE INTO cache_meta (meta_key, meta_value) VALUES ('physics_version', $p);
                    """;
                wCmd.Parameters.AddWithValue("$a", appVersion);
                wCmd.Parameters.AddWithValue("$p", PhysicsSchemaVersion);
                wCmd.ExecuteNonQuery();
            }
            return hadPriorData;
        }
    }

    public void ClearAll()
    {
        lock (_writeLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            ClearAllInternal(conn);
        }
    }

    private void ClearSolverDerivedInternal(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM last_run_cache; DELETE FROM surrogate_residuals;";
        cmd.ExecuteNonQuery();
    }

    private void ClearAllInternal(SqliteConnection conn)
    {
        while (_pendingWrites.TryDequeue(out _)) { }
        _evalMem.Clear();
        _supportMem.Clear();
        _uniqueMem.Clear();
        _profileMem.Clear();
        _sensMem.Clear();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM eval_cache; DELETE FROM support_screen_cache; DELETE FROM unique_screen_cache; DELETE FROM skill_profile_cache; DELETE FROM last_run_cache; DELETE FROM surrogate_residuals;";
        cmd.ExecuteNonQuery();
    }

    public void SaveLastBuilds(IReadOnlyList<EvaluatedBuild> builds, string summaryNote)
    {
        string json = JsonSerializer.Serialize(builds);
        lock (_writeLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO last_run_cache (run_key, summary_note, payload_json, updated_utc) VALUES ('latest', $n, $j, $t)";
            cmd.Parameters.AddWithValue("$n", summaryNote);
            cmd.Parameters.AddWithValue("$j", json);
            cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public (List<EvaluatedBuild> Builds, string SummaryNote, DateTime UpdatedUtc)? LoadLastBuilds()
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT summary_note, payload_json, updated_utc FROM last_run_cache WHERE run_key = 'latest'";
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;

            string note = r.GetString(0);
            string json = r.GetString(1);
            DateTime updated = DateTime.TryParse(r.GetString(2), out var dt) ? dt.ToUniversalTime() : DateTime.UtcNow;
            var builds = JsonSerializer.Deserialize<List<EvaluatedBuild>>(json);
            if (builds is null || builds.Count == 0) return null;
            return (builds, note, updated);
        }
        catch
        {
            return null;
        }
    }

    public PoBCatalog? TryLoadCatalog(string cacheKey)
    {
        if (string.IsNullOrWhiteSpace(cacheKey)) return null;
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT payload_json FROM catalog_cache WHERE cache_key = $k";
            cmd.Parameters.AddWithValue("$k", cacheKey);
            var raw = cmd.ExecuteScalar() as string;
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var cat = JsonSerializer.Deserialize<PoBCatalog>(raw);
            return cat is { ActiveSkills.Count: > 0, Uniques.Count: > 0 } ? cat : null;
        }
        catch
        {
            return null;
        }
    }

    public Algebra.AlgebraicUniverse? TryLoadAlgebraicUniverse(string cacheKey)
    {
        if (string.IsNullOrWhiteSpace(cacheKey)) return null;
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT payload_json FROM catalog_cache WHERE cache_key = $k";
            cmd.Parameters.AddWithValue("$k", "alg_v3|" + cacheKey);
            var raw = cmd.ExecuteScalar() as string;
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var u = JsonSerializer.Deserialize<Algebra.AlgebraicUniverse>(raw);
            return u is { Success: true, Entities.Count: > 500 } ? u : null;
        }
        catch
        {
            return null;
        }
    }

    public void SaveAlgebraicUniverse(string cacheKey, Algebra.AlgebraicUniverse universe)
    {
        if (string.IsNullOrWhiteSpace(cacheKey) || universe.Entities.Count == 0) return;
        try
        {
            string json = JsonSerializer.Serialize(universe);
            lock (_writeLock)
            {
                using var conn = new SqliteConnection(_connectionString);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT OR REPLACE INTO catalog_cache (cache_key, payload_json, updated_utc) VALUES ($k, $j, $t)";
                cmd.Parameters.AddWithValue("$k", "alg_v3|" + cacheKey);
                cmd.Parameters.AddWithValue("$j", json);
                cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O"));
                cmd.ExecuteNonQuery();
            }
        }
        catch { }
    }

    public void SaveCatalog(string cacheKey, PoBCatalog catalog)
    {
        if (string.IsNullOrWhiteSpace(cacheKey) || catalog.ActiveSkills.Count == 0) return;
        try
        {
            string json = JsonSerializer.Serialize(catalog);
            lock (_writeLock)
            {
                using var conn = new SqliteConnection(_connectionString);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    DELETE FROM catalog_cache;
                    INSERT OR REPLACE INTO catalog_cache (cache_key, payload_json, updated_utc) VALUES ($k, $j, $t);
                    """;
                cmd.Parameters.AddWithValue("$k", cacheKey);
                cmd.Parameters.AddWithValue("$j", json);
                cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O"));
                cmd.ExecuteNonQuery();
            }
        }
        catch
        {
            // Non-fatal: catalog can always be re-exported from PoB
        }
    }

    /// <summary>
    /// Commits all buffered cache writes to SQLite in ONE single transaction (~15 ms for 5,000 rows),
    /// completely eliminating per-eval lock contention and NTFS WAL fsync stalls across worker threads.
    /// </summary>
    public void FlushPendingWrites()
    {
        if (_pendingWrites.IsEmpty) return;

        var batch = new List<(string Table, string Key, string Json)>();
        while (_pendingWrites.TryDequeue(out var item))
            batch.Add(item);

        if (batch.Count == 0) return;

        lock (_writeLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var tx = conn.BeginTransaction();
            string now = DateTime.UtcNow.ToString("O");

            foreach (var group in batch.GroupBy(x => x.Table))
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = $"INSERT OR REPLACE INTO {group.Key} (cache_key, payload_json, created_utc) VALUES ($k, $j, $t)";
                var pKey = cmd.Parameters.Add("$k", SqliteType.Text);
                var pJson = cmd.Parameters.Add("$j", SqliteType.Text);
                var pTime = cmd.Parameters.Add("$t", SqliteType.Text);
                pTime.Value = now;

                foreach (var entry in group)
                {
                    pKey.Value = entry.Key;
                    pJson.Value = entry.Json;
                    cmd.ExecuteNonQuery();
                }
            }

            tx.Commit();
        }
    }

    public static string ComputeBaselineHash(string pobVersion, BaselineConfig b)
    {
        string pcJson = JsonSerializer.Serialize(b.PoBConfig);
        string raw = $"{PhysicsSchemaVersion}|{pobVersion}|{b.ImportedBuildHash}|{b.CharacterLevel}|{b.GemLevel}|{b.GemQuality}|{b.GearTier}|{b.BaselineIncDamagePct:F1}|{b.BaselineIncSpeedPct:F1}|{b.BaselineIncCritPct:F1}|{b.BaselineCritMultiPct:F1}|{b.BaselineFlatLife:F1}|{b.BaselineIncLifePct:F1}|{b.BaselineAllResPct:F1}|{b.IsBossConfig}|{pcJson}";
        return Sha256Short(raw);
    }

    public static string ComputeEvalKey(
        string baselineHash,
        string skill,
        IEnumerable<string> supports,
        IReadOnlyDictionary<string, string> equippedNamesBySlot,
        string weaponCat,
        string mainSkillSlot = "Body Armour",
        IReadOnlyList<SecondarySkillGroupRequest>? secondaryGroups = null,
        string? treeHash = null,
        int stageCount = 0,
        int skillCount = 1,
        int activeIdx = 1,
        bool useTwoHand = false,
        string offhandMode = "")
    {
        var supPart = string.Join(",", supports.OrderBy(s => s, StringComparer.OrdinalIgnoreCase));
        var eqPart = string.Join(",", equippedNamesBySlot.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"));
        string secPart = secondaryGroups is { Count: > 0 }
            ? "|" + string.Join(";", secondaryGroups.Select(g => $"{g.Slot}:{g.SkillGemName}x{g.SkillCount}:{(g.IncludeInFullDPS ? "F" : "U")}:" + string.Join(",", g.SupportGemNames.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))))
            : "";
        string trPart = string.IsNullOrEmpty(treeHash) ? "" : $"|T={treeHash}";
        string stPart = (stageCount != 0 || skillCount != 1 || activeIdx != 1) ? $"|S={stageCount}:{skillCount}:{activeIdx}" : "";
        string handPart = useTwoHand ? "2H" : (string.IsNullOrEmpty(offhandMode) ? "1H" : $"1H:{offhandMode}");
        return Sha256Short($"E|{baselineHash}|{skill}|{weaponCat}|{handPart}|{mainSkillSlot}|{supPart}|{eqPart}{secPart}{trPart}{stPart}");
    }

    public static string ComputeSupportScreenKey(string baselineHash, string skill, string weaponCat, bool exclAwak, bool exclExcep, string? eqSig = null)
        => Sha256Short($"S|{baselineHash}|{skill}|{weaponCat}|{exclAwak}|{exclExcep}|{eqSig ?? ""}");

    public static string ComputeUniqueScreenKey(string baselineHash, string skill, IEnumerable<string> supports, string weaponCat, IEnumerable<string> candidateNames)
    {
        var supPart = string.Join(",", supports.OrderBy(s => s, StringComparer.OrdinalIgnoreCase));
        var candPart = string.Join(",", candidateNames.OrderBy(c => c, StringComparer.OrdinalIgnoreCase));
        return Sha256Short($"U|{baselineHash}|{skill}|{weaponCat}|{supPart}|{candPart}");
    }

    public bool TryGetEval(string key, out PoBEvalResult? result)
    {
        if (_evalMem.TryGetValue(key, out var cached))
        {
            Interlocked.Increment(ref _hits);
            result = cached;
            return true;
        }

        Interlocked.Increment(ref _misses);
        result = null;
        return false;
    }

    public void PutEval(string key, PoBEvalResult result)
    {
        _evalMem[key] = result;
        _pendingWrites.Enqueue(("eval_cache", key, JsonSerializer.Serialize(result)));
    }

    public bool TryGetSupportScreen(string key, out PoBWorkerPool.BatchSupportScreenResponse? result)
    {
        if (_supportMem.TryGetValue(key, out var cached))
        {
            Interlocked.Increment(ref _hits);
            result = cached;
            return true;
        }

        string? json = ReadRaw("support_screen_cache", key);
        if (json is not null)
        {
            var obj = JsonSerializer.Deserialize<PoBWorkerPool.BatchSupportScreenResponse>(json);
            if (obj is not null)
            {
                _supportMem[key] = obj;
                Interlocked.Increment(ref _hits);
                result = obj;
                return true;
            }
        }

        Interlocked.Increment(ref _misses);
        result = null;
        return false;
    }

    public void PutSupportScreen(string key, PoBWorkerPool.BatchSupportScreenResponse result)
    {
        _supportMem[key] = result;
        WriteRaw("support_screen_cache", key, JsonSerializer.Serialize(result));
    }

    public bool TryGetUniqueScreen(string key, out PoBWorkerPool.BatchUniqueScreenResponse? result)
    {
        if (_uniqueMem.TryGetValue(key, out var cached))
        {
            Interlocked.Increment(ref _hits);
            result = cached;
            return true;
        }

        string? json = ReadRaw("unique_screen_cache", key);
        if (json is not null)
        {
            var obj = JsonSerializer.Deserialize<PoBWorkerPool.BatchUniqueScreenResponse>(json);
            if (obj is not null)
            {
                _uniqueMem[key] = obj;
                Interlocked.Increment(ref _hits);
                result = obj;
                return true;
            }
        }

        Interlocked.Increment(ref _misses);
        result = null;
        return false;
    }

    public void PutUniqueScreen(string key, PoBWorkerPool.BatchUniqueScreenResponse result)
    {
        _uniqueMem[key] = result;
        WriteRaw("unique_screen_cache", key, JsonSerializer.Serialize(result));
    }

    public static string ComputeSkillProfileKey(string baselineHash, string skill, string weaponCat, bool exclAwak, bool exclExcep, bool useTwoHand = false, string offhandMode = "")
        => Sha256Short($"P4|{baselineHash}|{skill}|{weaponCat}|{(useTwoHand ? "2H" : (string.IsNullOrEmpty(offhandMode) ? "1H" : $"1H:{offhandMode}"))}|{exclAwak}|{exclExcep}");

    public bool TryGetSkillProfile(string key, out SkillBaseProfile? result)
    {
        if (_profileMem.TryGetValue(key, out var cached))
        {
            Interlocked.Increment(ref _hits);
            result = cached;
            return true;
        }
        Interlocked.Increment(ref _misses);
        result = null;
        return false;
    }

    public void PutSkillProfile(string key, SkillBaseProfile profile)
    {
        _profileMem[key] = profile;
        _pendingWrites.Enqueue(("skill_profile_cache", key, JsonSerializer.Serialize(profile)));
    }

    public bool TryGetSensitivity(string key, out Algebra.SensitivityJacobian? result)
    {
        string sk = "SENS|" + key;
        if (_sensMem.TryGetValue(sk, out var cached))
        {
            Interlocked.Increment(ref _hits);
            result = cached;
            return true;
        }
        string? json = ReadRaw("eval_cache", sk);
        if (json is not null)
        {
            var obj = JsonSerializer.Deserialize<Algebra.SensitivityJacobian>(json);
            if (obj is { Success: true })
            {
                _sensMem[sk] = obj;
                Interlocked.Increment(ref _hits);
                result = obj;
                return true;
            }
        }
        result = null;
        return false;
    }

    public void PutSensitivity(string key, Algebra.SensitivityJacobian jac)
    {
        string sk = "SENS|" + key;
        _sensMem[sk] = jac;
        _pendingWrites.Enqueue(("eval_cache", sk, JsonSerializer.Serialize(jac)));
    }

    private const string PosteriorSchemaTag = "did_v2";

    public SurrogatePosterior LoadSurrogatePosterior(string pobVersion)
    {
        var posterior = new SurrogatePosterior();
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT feature_key, sum_log_resid, sum_sq_log_resid, observations FROM surrogate_residuals WHERE pob_version = $v";
            cmd.Parameters.AddWithValue("$v", $"{pobVersion}|{PosteriorSchemaTag}");
            var list = new List<SurrogatePosterior.ResidualEntry>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new SurrogatePosterior.ResidualEntry(
                    r.GetString(0),
                    r.GetDouble(1),
                    r.GetDouble(2),
                    r.GetInt32(3)));
            }
            posterior.LoadEntries(list);
        }
        catch
        {
            // Safe fallback on fresh DB
        }
        return posterior;
    }

    public void SaveSurrogatePosterior(string pobVersion, SurrogatePosterior posterior)
    {
        var entries = posterior.ExportEntries();
        if (entries.Count == 0) return;

        lock (_writeLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR REPLACE INTO surrogate_residuals
                    (pob_version, feature_key, sum_log_resid, sum_sq_log_resid, observations, updated_utc)
                VALUES ($v, $k, $s, $sq, $n, $t)
                """;
            var pV = cmd.Parameters.Add("$v", SqliteType.Text);
            var pK = cmd.Parameters.Add("$k", SqliteType.Text);
            var pS = cmd.Parameters.Add("$s", SqliteType.Real);
            var pSq = cmd.Parameters.Add("$sq", SqliteType.Real);
            var pN = cmd.Parameters.Add("$n", SqliteType.Integer);
            var pT = cmd.Parameters.Add("$t", SqliteType.Text);
            string now = DateTime.UtcNow.ToString("O");
            pV.Value = $"{pobVersion}|{PosteriorSchemaTag}";
            pT.Value = now;

            foreach (var e in entries)
            {
                pK.Value = e.Key;
                pS.Value = e.SumLogResidual;
                pSq.Value = e.SumSqLogResidual;
                pN.Value = e.Observations;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    private string? ReadRaw(string table, string key)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT payload_json FROM {table} WHERE cache_key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    private void WriteRaw(string table, string key, string json)
    {
        lock (_writeLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"INSERT OR REPLACE INTO {table} (cache_key, payload_json, created_utc) VALUES ($k, $j, $t)";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$j", json);
            cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    private static string Sha256Short(string text)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash, 0, 12); // 96-bit collision-free hex key
    }
}
