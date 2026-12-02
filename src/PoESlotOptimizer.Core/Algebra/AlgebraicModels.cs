using System.Text.Json.Serialization;

namespace PoESlotOptimizer.Core.Algebra;

/// <summary>
/// Universal modifier operation in PoB's ModDB algebra.
/// Maps directly onto a typed commutative monoid / lattice:
///   - Base / Inc: additive monoid (R, +, 0)
///   - More: log-additive monoid (R, +, 0) via ln(1 + v/100)
///   - Flag: boolean join-semilattice ({0,1}, OR, 0)
///   - Override / Min / Max: tropical/order lattice
/// </summary>
public enum ModOp
{
    Base = 0,
    Inc = 1,
    More = 2,
    Flag = 3,
    Override = 4,
    Min = 5,
    Max = 6,
    List = 7
}

/// <summary>
/// Typed morphism coupling extracted verbatim from PoB's ModList tag structure.
/// Every non-None coupling represents a typed morphism f : SourceObject -> TargetStat in C_PoB.
/// </summary>
public enum CouplingKind
{
    None = 0,
    PerStat = 1,
    Multiplier = 2,
    Condition = 3,
    StatThreshold = 4,
    ConvertTo = 5,
    ExtraAs = 6,
    Limit = 7,
    SkillType = 8
}

/// <summary>
/// Lossless atomic modifier entry exported directly from PoB's ModParser / ModList.
/// Uses compact interned integer stat/tag IDs for cache density and O(nnz) sparse algebra.
/// </summary>
public sealed class ModAtom
{
    [JsonPropertyName("S")] public int StatId { get; set; } = -1;
    [JsonPropertyName("O")] public ModOp Op { get; set; }
    [JsonPropertyName("V")] public float Value { get; set; }
    [JsonPropertyName("F")] public uint ModFlags { get; set; }
    [JsonPropertyName("K")] public uint KeywordFlags { get; set; }
    [JsonPropertyName("C")] public CouplingKind Coupling { get; set; }
    [JsonPropertyName("T")] public int SourceTagId { get; set; } = -1;
    [JsonPropertyName("D")] public float Divisor { get; set; } = 1f;
    [JsonPropertyName("N")] public bool Negated { get; set; }
}

/// <summary>
/// Uniform representation of ANY PoB game entity (ActiveSkill, SupportGem, UtilityGem,
/// AuraGem, UniqueItem, PassiveNode, AscendancyNode, Keystone, MasteryEffect,
/// EldritchImplicit, WatchersEyeMod) with zero hardcoded entity-name logic.
/// </summary>
public sealed class AlgebraicEntity
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public string SubKind { get; set; } = "";
    public string Slot { get; set; } = "";
    public string Group { get; set; } = "";
    public int Tier { get; set; }
    public int NodeId { get; set; }
    public string RawLine { get; set; } = "";
    public List<string> WeaponTypes { get; set; } = new();
    public List<int> SkillTypes { get; set; } = new();
    public List<int> RequireSkillTypes { get; set; } = new();
    public List<int> ExcludeSkillTypes { get; set; } = new();
    public List<int> AddSkillTypes { get; set; } = new();
    public List<ModAtom> Atoms { get; set; } = new();
}

/// <summary>
/// Complete PoE-agnostic algebraic universe exported once from PoB's Lua runtime and cached in SQLite.
/// </summary>
public sealed class AlgebraicUniverse
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public List<string> StatTable { get; set; } = new();
    public List<string> TagTable { get; set; } = new();
    public Dictionary<string, string> SkillTypeNames { get; set; } = new();
    public List<AlgebraicEntity> Entities { get; set; } = new();

    private Dictionary<string, int>? _statIdByName;
    private Dictionary<string, int>? _tagIdByName;
    private Dictionary<string, int>? _skillTypeIdByName;
    private Dictionary<string, List<AlgebraicEntity>>? _entitiesByKind;
    private Dictionary<string, AlgebraicEntity>? _entityByNameAndKind;

    public string GetStatName(int statId) =>
        statId >= 0 && statId < StatTable.Count ? StatTable[statId] : "";

    public string GetTagName(int tagId) =>
        tagId >= 0 && tagId < TagTable.Count ? TagTable[tagId] : "";

    public int FindStatId(string name)
    {
        EnsureIndexes();
        return _statIdByName!.TryGetValue(name, out int id) ? id : -1;
    }

    public int FindTagId(string name)
    {
        EnsureIndexes();
        return _tagIdByName!.TryGetValue(name, out int id) ? id : -1;
    }

    public int FindSkillTypeId(string name)
    {
        EnsureIndexes();
        return _skillTypeIdByName!.TryGetValue(name, out int id) ? id : -1;
    }

    public IReadOnlyList<AlgebraicEntity> GetEntitiesByKind(string kind)
    {
        EnsureIndexes();
        return _entitiesByKind!.TryGetValue(kind, out var list) ? list : Array.Empty<AlgebraicEntity>();
    }

    public AlgebraicEntity? FindEntity(string kind, string name)
    {
        EnsureIndexes();
        return _entityByNameAndKind!.TryGetValue($"{kind}:{name}", out var e) ? e : null;
    }

    private void EnsureIndexes()
    {
        if (_statIdByName is not null) return;

        var sMap = new Dictionary<string, int>(StatTable.Count, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < StatTable.Count; i++) sMap[StatTable[i]] = i;

        var tMap = new Dictionary<string, int>(TagTable.Count, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < TagTable.Count; i++) tMap[TagTable[i]] = i;

        var stMap = new Dictionary<string, int>(SkillTypeNames.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (idStr, name) in SkillTypeNames)
        {
            if (int.TryParse(idStr, out int id))
                stMap[name] = id;
        }

        var byKind = new Dictionary<string, List<AlgebraicEntity>>(StringComparer.OrdinalIgnoreCase);
        var byNK = new Dictionary<string, AlgebraicEntity>(Entities.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var e in Entities)
        {
            if (!byKind.TryGetValue(e.Kind, out var list))
            {
                list = new List<AlgebraicEntity>();
                byKind[e.Kind] = list;
            }
            list.Add(e);
            byNK.TryAdd($"{e.Kind}:{e.Name}", e);
        }

        _statIdByName = sMap;
        _tagIdByName = tMap;
        _skillTypeIdByName = stMap;
        _entitiesByKind = byKind;
        _entityByNameAndKind = byNK;
    }
}

/// <summary>
/// Local log-elasticity Jacobian computed directly by PoB's own LuaJIT calculator:
///   g_dps[k]    = d(ln FullDPS) / d(m_k)
///   g_ehp[k]    = d(ln TotalEHP) / d(m_k)
///   g_maxhit[k] = d(ln MinMaxHit) / d(m_k)
/// Enables microsecond first-order scoring &lt;phi(entity), g&gt; with zero hardcoded PoE damage math.
/// </summary>
public sealed class SensitivityJacobian
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public double BaseDps { get; set; }
    public double BaseEhp { get; set; }
    public double BaseMinMaxHit { get; set; }
    public Dictionary<string, double> DpsPerUnit { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, double> EhpPerUnit { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, double> MaxHitPerUnit { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
