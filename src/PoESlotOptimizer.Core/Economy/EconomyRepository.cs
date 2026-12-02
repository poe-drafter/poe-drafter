using Microsoft.Data.Sqlite;
using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Economy;

/// <summary>
/// Local SQLite store for timestamped poe.ninja economy snapshots and cached PoB evaluations.
/// Runs 100% offline between refreshes and preserves price history.
/// </summary>
public sealed class EconomyRepository
{
    private readonly string _connectionString;

    public EconomyRepository(string dbPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        _connectionString = $"Data Source={dbPath}";
        InitializeSchema();
    }

    public static string DefaultDbPath
    {
        get
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string newPath = Path.Combine(localAppData, "PoEDrafter", "economy.db");
            string legacyPath = Path.Combine(localAppData, "PoESlotOptimizer", "economy.db");
            try
            {
                if (!File.Exists(newPath) && File.Exists(legacyPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(newPath)!);
                    File.Copy(legacyPath, newPath, overwrite: false);
                }
            }
            catch { }
            return newPath;
        }
    }

    private void InitializeSchema()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS snapshots (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                league TEXT NOT NULL,
                fetched_at_utc TEXT NOT NULL,
                divine_chaos_rate REAL NOT NULL,
                total_items INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS prices (
                snapshot_id INTEGER NOT NULL,
                is_gem INTEGER NOT NULL,
                name TEXT NOT NULL,
                category TEXT NOT NULL,
                base_type TEXT NOT NULL,
                chaos_value REAL NOT NULL,
                six_link_chaos_value REAL NOT NULL DEFAULT 0,
                divine_value REAL NOT NULL,
                listing_count INTEGER NOT NULL,
                sparkline_change_pct REAL NOT NULL,
                PRIMARY KEY (snapshot_id, is_gem, name),
                FOREIGN KEY (snapshot_id) REFERENCES snapshots(id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS idx_snapshots_league_time
                ON snapshots (league, fetched_at_utc DESC);
            """;
        cmd.ExecuteNonQuery();

        // Backwards-compatible migration for existing SQLite databases created before v0.12.0
        try
        {
            using var alter = conn.CreateCommand();
            alter.CommandText = "ALTER TABLE prices ADD COLUMN six_link_chaos_value REAL NOT NULL DEFAULT 0;";
            alter.ExecuteNonQuery();
        }
        catch { /* Column already exists */ }
    }

    public long SaveSnapshot(EconomySnapshot snapshot)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var tx = conn.BeginTransaction();

        using (var ins = conn.CreateCommand())
        {
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT INTO snapshots (league, fetched_at_utc, divine_chaos_rate, total_items)
                VALUES ($league, $fetched, $div, $total);
                SELECT last_insert_rowid();
                """;
            ins.Parameters.AddWithValue("$league", snapshot.League);
            ins.Parameters.AddWithValue("$fetched", snapshot.FetchedAtUtc.ToString("O"));
            ins.Parameters.AddWithValue("$div", snapshot.DivineChaosRate);
            ins.Parameters.AddWithValue("$total", snapshot.TotalItems);
            snapshot.Id = (long)(ins.ExecuteScalar() ?? 0L);
        }

        using (var pcmd = conn.CreateCommand())
        {
            pcmd.Transaction = tx;
            pcmd.CommandText = """
                INSERT OR REPLACE INTO prices
                    (snapshot_id, is_gem, name, category, base_type, chaos_value, six_link_chaos_value, divine_value, listing_count, sparkline_change_pct)
                VALUES
                    ($sid, $gem, $name, $cat, $base, $chaos, $sixChaos, $div, $cnt, $spark);
                """;
            var pSid = pcmd.Parameters.Add("$sid", SqliteType.Integer);
            var pGem = pcmd.Parameters.Add("$gem", SqliteType.Integer);
            var pName = pcmd.Parameters.Add("$name", SqliteType.Text);
            var pCat = pcmd.Parameters.Add("$cat", SqliteType.Text);
            var pBase = pcmd.Parameters.Add("$base", SqliteType.Text);
            var pChaos = pcmd.Parameters.Add("$chaos", SqliteType.Real);
            var pSixChaos = pcmd.Parameters.Add("$sixChaos", SqliteType.Real);
            var pDiv = pcmd.Parameters.Add("$div", SqliteType.Real);
            var pCnt = pcmd.Parameters.Add("$cnt", SqliteType.Integer);
            var pSpark = pcmd.Parameters.Add("$spark", SqliteType.Real);

            pSid.Value = snapshot.Id;

            void InsertDict(Dictionary<string, PriceEntry> dict, int isGem)
            {
                pGem.Value = isGem;
                foreach (var entry in dict.Values)
                {
                    pName.Value = entry.Name;
                    pCat.Value = entry.Category;
                    pBase.Value = entry.BaseType;
                    pChaos.Value = entry.ChaosValue;
                    pSixChaos.Value = entry.SixLinkChaosValue;
                    pDiv.Value = entry.DivineValue;
                    pCnt.Value = entry.ListingCount;
                    pSpark.Value = entry.SparklineChangePct;
                    pcmd.ExecuteNonQuery();
                }
            }

            InsertDict(snapshot.UniquePrices, 0);
            InsertDict(snapshot.GemPrices, 1);
        }

        tx.Commit();
        return snapshot.Id;
    }

    public List<SnapshotSummary> ListSnapshots(string? league = null, int limit = 25)
    {
        var list = new List<SnapshotSummary>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = league is null
            ? "SELECT id, league, fetched_at_utc, divine_chaos_rate, total_items FROM snapshots ORDER BY id DESC LIMIT $lim"
            : "SELECT id, league, fetched_at_utc, divine_chaos_rate, total_items FROM snapshots WHERE league = $league ORDER BY id DESC LIMIT $lim";
        if (league is not null) cmd.Parameters.AddWithValue("$league", league);
        cmd.Parameters.AddWithValue("$lim", limit);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new SnapshotSummary
            {
                Id = reader.GetInt64(0),
                League = reader.GetString(1),
                FetchedAtUtc = DateTime.Parse(reader.GetString(2)).ToUniversalTime(),
                DivineChaosRate = reader.GetDouble(3),
                TotalItems = reader.GetInt32(4)
            });
        }
        return list;
    }

    public EconomySnapshot? LoadLatestSnapshot(string? league = null)
    {
        var summaries = ListSnapshots(league, 1);
        if (summaries.Count == 0) return null;
        return LoadSnapshotById(summaries[0].Id);
    }

    public EconomySnapshot? LoadSnapshotById(long id)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        EconomySnapshot? snap = null;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id, league, fetched_at_utc, divine_chaos_rate, total_items FROM snapshots WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            snap = new EconomySnapshot
            {
                Id = r.GetInt64(0),
                League = r.GetString(1),
                FetchedAtUtc = DateTime.Parse(r.GetString(2)).ToUniversalTime(),
                DivineChaosRate = r.GetDouble(3),
                TotalItems = r.GetInt32(4)
            };
        }

        using (var pcmd = conn.CreateCommand())
        {
            pcmd.CommandText = "SELECT is_gem, name, category, base_type, chaos_value, six_link_chaos_value, divine_value, listing_count, sparkline_change_pct FROM prices WHERE snapshot_id = $id";
            pcmd.Parameters.AddWithValue("$id", id);
            using var r = pcmd.ExecuteReader();
            while (r.Read())
            {
                bool isGem = r.GetInt32(0) == 1;
                var entry = new PriceEntry
                {
                    Name = r.GetString(1),
                    Category = r.GetString(2),
                    BaseType = r.GetString(3),
                    ChaosValue = r.GetDouble(4),
                    SixLinkChaosValue = r.IsDBNull(5) ? 0.0 : r.GetDouble(5),
                    DivineValue = r.GetDouble(6),
                    ListingCount = r.GetInt32(7),
                    SparklineChangePct = r.GetDouble(8)
                };
                if (isGem) snap.GemPrices[entry.Name] = entry;
                else snap.UniquePrices[entry.Name] = entry;
            }
        }

        return snap;
    }

    /// <summary>
    /// Applies prices from an EconomySnapshot onto a live PoBCatalog in-place.
    /// </summary>
    public static void ApplySnapshotPrices(PoBCatalog catalog, EconomySnapshot snapshot)
    {
        foreach (var u in catalog.Uniques)
        {
            if (snapshot.UniquePrices.TryGetValue(u.Name, out var pe))
            {
                u.ChaosPrice = pe.ChaosValue;
                u.SixLinkChaosPrice = pe.SixLinkChaosValue;
                u.DivinePrice = pe.DivineValue;
                u.ListingCount = pe.ListingCount;
                u.SparklineChangePct = pe.SparklineChangePct;
                u.HasLivePrice = true;
            }
            else
            {
                u.ChaosPrice = 0;
                u.SixLinkChaosPrice = 0;
                u.DivinePrice = 0;
                u.ListingCount = 0;
                u.HasLivePrice = false;
            }
        }

        foreach (var s in catalog.ActiveSkills)
        {
            if (snapshot.GemPrices.TryGetValue(s.Name, out var pe))
                s.ChaosPrice = pe.ChaosValue;
            else
                s.ChaosPrice = s.Name.Contains(" of ") ? 20.0 : 1.0;
        }

        foreach (var sup in catalog.SupportGems)
        {
            string lookup = sup.Name.EndsWith(" Support", StringComparison.OrdinalIgnoreCase)
                ? sup.Name
                : sup.Name + " Support";
            if (snapshot.GemPrices.TryGetValue(lookup, out var pe) || snapshot.GemPrices.TryGetValue(sup.Name, out pe))
            {
                sup.ChaosPrice = pe.ChaosValue;
                sup.HasLivePrice = true;
            }
            else
            {
                sup.HasLivePrice = false;
                sup.ChaosPrice = sup.IsExceptional ? snapshot.DivineChaosRate * 15.0
                    : sup.IsAwakened ? snapshot.DivineChaosRate * 2.0
                    : 1.0;
            }
        }
    }
}
