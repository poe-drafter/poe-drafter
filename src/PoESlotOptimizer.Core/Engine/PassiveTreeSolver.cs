using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using PoESlotOptimizer.Core.Algebra;
using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Engine;

public sealed class TreeAscendancyExport
{
    public int AscendClassId { get; set; }
    public string Name { get; set; } = "";
    public int StartNodeId { get; set; }
}

public sealed class TreeClassExport
{
    public int ClassId { get; set; }
    public string Name { get; set; } = "";
    public int StartNodeId { get; set; }
    public List<TreeAscendancyExport> Ascendancies { get; set; } = new();
}

public sealed class TreeNodeExport
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "Normal";
    public string AscendancyName { get; set; } = "";
    public int GroupId { get; set; }
    public int[] Neighbors { get; set; } = Array.Empty<int>();
    public ModFeatureVec BaseVec { get; set; }
    public List<TaggedModDelta> Deltas { get; set; } = new();
    public float IncLife { get; set; }
    public float FlatLife { get; set; }
    public float IncArmour { get; set; }
    public float IncEvasion { get; set; }
    public float IncEs { get; set; }
    public float SpellSuppress { get; set; }
    public float FlatAcc { get; set; }
    public float IncAcc { get; set; }
    public float ManaResEff { get; set; }
    public float Str { get; set; }
    public float Dex { get; set; }
    public float Int { get; set; }
    public float ManaSustain { get; set; }
    public float BlockChance { get; set; }
    public float SpellBlockChance { get; set; }
    public float BlockChanceMax { get; set; }
    public float ShieldBlockChance { get; set; }
    public float ShieldSpellBlockChance { get; set; }
    public float DualWieldBlockChance { get; set; }
    public float StaffBlockChance { get; set; }
    public float StaffSpellBlockChance { get; set; }
    public float MaxFireRes { get; set; }
    public float MaxColdRes { get; set; }
    public float MaxLightRes { get; set; }
    public float MaxChaosRes { get; set; }
    public float PhysTakenAsEle { get; set; }
    public float LifeRegenPct { get; set; }
    public float EnduranceMax { get; set; }
    public float MoveSpeed { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public int[] KeystonesInRadius { get; set; } = Array.Empty<int>();
    public bool IsMultipleChoice { get; set; }
    public bool IsMultipleChoiceOption { get; set; }
    public string GrantedTriggerSkillId { get; set; } = "";

    public float GetEffectiveBlock(bool usesShield, bool isDualWield, bool usesStaff) =>
        BlockChance
        + (usesShield ? ShieldBlockChance : 0f)
        + (isDualWield ? DualWieldBlockChance : 0f)
        + (usesStaff ? StaffBlockChance : 0f);

    public float GetEffectiveSpellBlock(bool usesShield, bool usesStaff) =>
        SpellBlockChance
        + (usesShield ? ShieldSpellBlockChance : 0f)
        + (usesStaff ? StaffSpellBlockChance : 0f);

    public float AvgMaxEleRes => (MaxFireRes + MaxColdRes + MaxLightRes) / 3f;
}

public sealed class TreeMasteryEffectExport
{
    public int EffectId { get; set; }
    public string Description { get; set; } = "";
    public string SpecialTag { get; set; } = "";
    public ModFeatureVec BaseVec { get; set; }
    public List<TaggedModDelta> Deltas { get; set; } = new();
    public float IncLife { get; set; }
    public float FlatLife { get; set; }
    public float IncArmour { get; set; }
    public float IncEvasion { get; set; }
    public float IncEs { get; set; }
    public float SpellSuppress { get; set; }
    public float ManaResEff { get; set; }
    public float BlockChance { get; set; }
    public float SpellBlockChance { get; set; }
    public float MaxEleRes { get; set; }
    public float PhysTakenAsEle { get; set; }
    public float LifeRegenPct { get; set; }
}

public sealed class TreeMasteryExport
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int GroupId { get; set; }
    public List<TreeMasteryEffectExport> Effects { get; set; } = new();
}

public sealed record TreeSolveDirective(
    IReadOnlyList<string>? AnchorKeystones = null,
    string ScalingAxis = "",          // "", "Str", "Dex", "Int", "Omni", "Mana", "EsToDmg", "PowerCharge", "ArmourStack"
    string ForceDefenseProfile = "",  // "", "Armour", "Evasion", "ArmourES", "EvasionES", "CI_ES", "Block"
    string TimelessConqueror = "",    // "", "Xibaqua", "Doryani", "Dominus", "Balbala", "Rakiata"
    bool PreferShieldBlock = false,
    bool PreferBrandLoop = false,
    bool PreferTotemProxy = false,
    string PreferredAscendancy = "",
    int GearTier = 1,
    bool StrictAscendancy = false,
    bool ForbidShieldKeystones = false,
    BuildConstraints? Constraints = null,
    IReadOnlyDictionary<int, double>? LiveNodePullbackWeights = null,
    string LiveJacobianKey = "");

public sealed class AuraExport
{
    public string Name { get; set; } = "";
    public bool IsDefensive { get; set; }
    public double ReservationPct { get; set; } = 50.0;
    public double ReservationFlat20 { get; set; }
    public ModFeatureVec BaseVec { get; set; }
    public List<TaggedModDelta> Deltas { get; set; } = new();
}

public sealed class TreeDataExport
{
    public List<TreeClassExport> Classes { get; set; } = new();
    public List<TreeNodeExport> Nodes { get; set; } = new();
    public List<TreeMasteryExport> Masteries { get; set; } = new();
    public List<AuraExport> Auras { get; set; } = new();
}

public sealed record SolvedTreeResult(
    SolvedTreeSpec TreeSpec,
    ModFeatureVec CombinedTreeAndAuraVec,
    double EstimatedDps,
    double TotalIncLife,
    double AnalyticalEhp = 0);

/// <summary>
/// Data-driven Matrix + Constrained Prize-Collecting Steiner-Tree Passive Tree, Ascendancy &amp; Aura Solver.
/// Precomputes PoB 3.30's real ~1,450-node passive tree graph, all connected 8-point Ascendancy paths,
/// and Aura ModLists once at startup, then solves a connected Lv90 (110-pt + 8-asc-pt) character in ~1-2 ms per skill.
/// </summary>
public sealed class PassiveTreeSolver
{
    private const int MainPassiveBudget = 110;
    private const double TargetTreeIncLife = 1.32;
    private const int MaxDefensePhasePoints = 52;

    /// <summary>
    /// Optional PoE-agnostic algebraic category loaded from PoB's lossless ModDB IR.
    /// When attached, Eldritch implicits, Watcher's Eye selection, and node valuation
    /// operate directly on PoB's native ModEldritch.lua, WatchersEye.lua, and full ModAtoms.
    /// </summary>
    public StatCouplingCategory? AlgebraicCategory { get; set; }

    // Natural Tree Keystones actively modeled by the Producer-Consumer Factor Graph
    private static readonly HashSet<string> SafeKeystones = new(StringComparer.OrdinalIgnoreCase)
    {
        "Resolute Technique",
        "Elemental Overload",
        "Point Blank",
        "Precise Technique",
        "Iron Reflexes",
        "Runebinder",
        "Ancestral Bond",
        "Ghost Dance",
        "Magebane",
        "Eldritch Battery",
        "Mind Over Matter",
        "Divine Shield",
        "Glancing Blows",
        "Versatile Combatant",
        "Acrobatics",
        "Iron Will",
        "Pain Attunement",
        "Lethe Shade",
        "Crimson Dance",
        "Perfect Agony",
        "Chaos Inoculation",
        "Wicked Ward",
        "Ghost Reaver",
        "Zealot's Oath"
    };

    internal sealed class AscendancyPath
    {
        public int ClassId;
        public string ClassName = "";
        public int ClassStartIdx;
        public int AscendClassId;
        public string AscendancyName = "";
        public int[] NodeIds = Array.Empty<int>();
        public TreeNodeExport[] Nodes = Array.Empty<TreeNodeExport>();
        public string[] NotableNames = Array.Empty<string>();
    }

    private sealed class MultipleChoiceAscTemplate
    {
        public int ClassId;
        public string ClassName = "";
        public int ClassStartIdx;
        public int AscendClassId;
        public string AscendancyName = "";
        public int[] BaseNodeIds = Array.Empty<int>();
        public TreeNodeExport[] BaseNodes = Array.Empty<TreeNodeExport>();
        public List<(TreeNodeExport Hub, List<TreeNodeExport> Options)> Hubs = new();
    }

    private readonly TreeNodeExport[] _mainNodes;
    private readonly Dictionary<int, int> _idToMainIdx;
    private readonly Dictionary<int, int> _classStartIdxByClassId;
    private readonly Dictionary<string, int> _keystoneIdxByName;
    private readonly Dictionary<int, TreeMasteryExport> _masteriesByGroupId;
    private readonly Dictionary<int, TreeMasteryExport> _masteriesByNodeId;
    private readonly List<(int SocketIdx, int[] KeystoneIndices)> _socketsWithKeystones;
    private readonly int[] _jewelSocketIndices;
    private readonly int[][] _adj;
    private readonly int[] _notableAndKeystoneIndices;
    private readonly int[] _lifeNotableIndices;
    private readonly int[] _esNotableIndices;
    private readonly int[] _suppressNotableIndices;
    private readonly int[] _blockNotableIndices;
    private readonly int[] _maxResNotableIndices;
    private readonly int[] _defenseNotableIndices;
    private readonly int[] _accuracyNotableIndices;
    private readonly int[] _reservationNotableIndices;
    private readonly int[] _manaSustainNotableIndices;
    private readonly int[] _attributeNotableIndices;
    private readonly List<AscendancyPath> _ascendancyPaths;
    private readonly List<MultipleChoiceAscTemplate> _multiChoiceAscTemplates = new();
    private readonly List<AuraExport> _auras;

    // Neutral 0-dummy BaselineConfig used when evaluating real tree + aura stat vectors
    private static readonly BaselineConfig ZeroDummyBaseline = new()
    {
        BaselineIncDamagePct = 0,
        BaselineIncSpeedPct = 0,
        BaselineIncCritPct = 0,
        BaselineCritMultiPct = 0,
        BaselineFlatLife = 0,
        BaselineIncLifePct = 0,
        BaselineAllResPct = 0
    };

    public PassiveTreeSolver(TreeDataExport data)
    {
        _auras = data.Auras;

        var mainList = new List<TreeNodeExport>(data.Nodes.Count);
        var ascNodesByName = new Dictionary<string, List<TreeNodeExport>>(StringComparer.OrdinalIgnoreCase);

        foreach (var n in data.Nodes)
        {
            if (string.IsNullOrEmpty(n.AscendancyName))
            {
                mainList.Add(n);
            }
            else
            {
                if (!ascNodesByName.TryGetValue(n.AscendancyName, out var list))
                {
                    list = new List<TreeNodeExport>();
                    ascNodesByName[n.AscendancyName] = list;
                }
                list.Add(n);
            }
        }

        _mainNodes = mainList.ToArray();
        _idToMainIdx = new Dictionary<int, int>(_mainNodes.Length);
        for (int i = 0; i < _mainNodes.Length; i++)
            _idToMainIdx[_mainNodes[i].Id] = i;

        // Build clean undirected adjacency lists on main tree
        var adjSets = new HashSet<int>[_mainNodes.Length];
        for (int i = 0; i < _mainNodes.Length; i++) adjSets[i] = new HashSet<int>();
        for (int i = 0; i < _mainNodes.Length; i++)
        {
            foreach (int nbId in _mainNodes[i].Neighbors)
            {
                if (_idToMainIdx.TryGetValue(nbId, out int j) && j != i)
                {
                    adjSets[i].Add(j);
                    adjSets[j].Add(i);
                }
            }
        }
        _adj = new int[_mainNodes.Length][];
        for (int i = 0; i < _mainNodes.Length; i++)
            _adj[i] = adjSets[i].ToArray();

        var notables = new List<int>();
        var lifeNotables = new List<int>();
        var esNotables = new List<int>();
        var suppressNotables = new List<int>();
        var blockNotables = new List<int>();
        var maxResNotables = new List<int>();
        var defenseNotables = new List<int>();
        var jewelSockets = new List<int>();
        var accNotables = new List<int>();
        var resNotables = new List<int>();
        var manaNotables = new List<int>();
        var attrNotables = new List<int>();
        _keystoneIdxByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        _socketsWithKeystones = new List<(int, int[])>();
        _classStartIdxByClassId = new Dictionary<int, int>();
        foreach (var cls in data.Classes)
        {
            if (_idToMainIdx.TryGetValue(cls.StartNodeId, out int sIdx))
                _classStartIdxByClassId[cls.ClassId] = sIdx;
        }
        _masteriesByGroupId = new Dictionary<int, TreeMasteryExport>();
        _masteriesByNodeId = new Dictionary<int, TreeMasteryExport>();
        foreach (var m in data.Masteries)
        {
            if (m.GroupId > 0 && m.Effects.Count > 0)
                _masteriesByGroupId[m.GroupId] = m;
            if (m.Id > 0 && m.Effects.Count > 0)
                _masteriesByNodeId[m.Id] = m;
        }

        for (int i = 0; i < _mainNodes.Length; i++)
        {
            var n = _mainNodes[i];
            if (n.Type == "Keystone" && !string.IsNullOrWhiteSpace(n.Name))
                _keystoneIdxByName[n.Name] = i;

            if (n.Type == "Socket")
                jewelSockets.Add(i);

            if (n.Type == "Notable" || (n.Type == "Keystone" && SafeKeystones.Contains(n.Name)))
                notables.Add(i);

            bool isLife = n.Type == "Notable" && (n.IncLife >= 0.05f || n.FlatLife >= 25f);
            bool isEs = n.Type == "Notable" && (n.IncEs >= 0.08f || n.Int >= 25f);
            bool isSupp = n.Type == "Notable" && n.SpellSuppress >= 6f;
            bool isBlock = n.Type == "Notable" && (
                n.BlockChance >= 3f || n.SpellBlockChance >= 3f
                || n.ShieldBlockChance >= 3f || n.ShieldSpellBlockChance >= 3f
                || n.DualWieldBlockChance >= 3f || n.StaffBlockChance >= 3f || n.StaffSpellBlockChance >= 3f
                || n.BlockChanceMax >= 1f);
            bool isMaxRes = n.Type == "Notable" && (
                n.MaxFireRes >= 1f || n.MaxColdRes >= 1f || n.MaxLightRes >= 1f || n.MaxChaosRes >= 1f
                || n.PhysTakenAsEle >= 3f || n.EnduranceMax >= 1f);

            if (isLife) lifeNotables.Add(i);
            if (isEs) esNotables.Add(i);
            if (isSupp) suppressNotables.Add(i);
            if (isBlock) blockNotables.Add(i);
            if (isMaxRes) maxResNotables.Add(i);
            if (isLife || isEs || isSupp
                || (n.Type == "Notable" && (n.IncArmour >= 0.16f || n.IncEvasion >= 0.16f)))
                defenseNotables.Add(i);

            if (n.Type == "Notable" && (n.FlatAcc >= 100f || n.IncAcc >= 0.14f))
                accNotables.Add(i);

            if (n.Type == "Notable" && n.ManaResEff >= 8f)
                resNotables.Add(i);

            if (n.Type == "Notable" && n.ManaSustain >= 15f)
                manaNotables.Add(i);

            if (n.Type == "Notable" && (n.Str >= 20f || n.Dex >= 20f || n.Int >= 20f || (n.Str + n.Dex + n.Int) >= 30f))
                attrNotables.Add(i);
        }

        // Index every Jewel Socket -> Keystones inside PoB's exact Large radius (for Timeless Jewel Conquerors!)
        for (int i = 0; i < _mainNodes.Length; i++)
        {
            var n = _mainNodes[i];
            if (n.Type != "Socket") continue;

            var ksInRad = new List<int>();
            if (n.KeystonesInRadius.Length > 0)
            {
                foreach (int kId in n.KeystonesInRadius)
                    if (_idToMainIdx.TryGetValue(kId, out int kIdx)) ksInRad.Add(kIdx);
            }
            else if (n.X != 0 || n.Y != 0)
            {
                // Fallback Euclidean Large radius (1800 tree units) if nodesInRadius wasn't populated
                foreach (var kv in _keystoneIdxByName)
                {
                    var kn = _mainNodes[kv.Value];
                    double dx = kn.X - n.X, dy = kn.Y - n.Y;
                    if (dx * dx + dy * dy <= 1800.0 * 1800.0)
                        ksInRad.Add(kv.Value);
                }
            }
            if (ksInRad.Count > 0)
                _socketsWithKeystones.Add((i, ksInRad.ToArray()));
        }

        _notableAndKeystoneIndices = notables.ToArray();
        _lifeNotableIndices = lifeNotables.ToArray();
        _esNotableIndices = esNotables.ToArray();
        _suppressNotableIndices = suppressNotables.ToArray();
        _blockNotableIndices = blockNotables.ToArray();
        _maxResNotableIndices = maxResNotables.ToArray();
        _defenseNotableIndices = defenseNotables.ToArray();
        _jewelSocketIndices = jewelSockets.ToArray();
        _accuracyNotableIndices = accNotables.ToArray();
        _reservationNotableIndices = resNotables.ToArray();
        _manaSustainNotableIndices = manaNotables.ToArray();
        _attributeNotableIndices = attrNotables.ToArray();

        // Precompute valid connected 8-point Ascendancy subtrees for all standard Ascendancies
        _ascendancyPaths = BuildAscendancyPaths(data.Classes, ascNodesByName);
    }

    public int MainNodeCount => _mainNodes.Length;
    public int AscendancyPathCount => _ascendancyPaths.Count;
    public int IndexedKeystoneCount => _keystoneIdxByName.Count;
    public int IndexedMasteryCount => _masteriesByGroupId.Count;
    public int TimelessSocketPairCount => _socketsWithKeystones.Count;

    private List<AscendancyPath> BuildAscendancyPaths(
        List<TreeClassExport> classes,
        Dictionary<string, List<TreeNodeExport>> ascNodesByName)
    {
        var allPaths = new List<AscendancyPath>();

        foreach (var cls in classes)
        {
            if (!_idToMainIdx.TryGetValue(cls.StartNodeId, out int startIdx))
                continue;

            foreach (var asc in cls.Ascendancies)
            {
                // Skip Scion Ascendant's cross-class starting point mechanics, while UNLOCKING PoE 3.30 Reliquarian & Luminary!
                if (asc.Name.Equals("Ascendant", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!ascNodesByName.TryGetValue(asc.Name, out var aNodes) || aNodes.Count < 4)
                    continue;

                var byId = aNodes.ToDictionary(n => n.Id);
                if (!byId.ContainsKey(asc.StartNodeId))
                    continue;

                // Build small undirected adjacency within this Ascendancy
                var localAdj = new Dictionary<int, List<int>>();
                foreach (var n in aNodes)
                {
                    var nbs = new List<int>();
                    foreach (int nb in n.Neighbors)
                        if (byId.ContainsKey(nb) && nb != n.Id) nbs.Add(nb);
                    localAdj[n.Id] = nbs;
                }
                foreach (var (u, nbs) in localAdj)
                {
                    foreach (int v in nbs)
                        if (!localAdj[v].Contains(u)) localAdj[v].Add(u);
                }

                // BFS from Ascendancy start (do NOT traverse through IsMultipleChoiceOption leaves)
                var dist = new Dictionary<int, int> { [asc.StartNodeId] = 0 };
                var parent = new Dictionary<int, int>();
                var q = new Queue<int>();
                q.Enqueue(asc.StartNodeId);
                while (q.Count > 0)
                {
                    int cur = q.Dequeue();
                    if (byId[cur].IsMultipleChoiceOption) continue;
                    foreach (int nb in localAdj[cur])
                    {
                        if (!dist.ContainsKey(nb))
                        {
                            dist[nb] = dist[cur] + 1;
                            parent[nb] = cur;
                            q.Enqueue(nb);
                        }
                    }
                }

                List<int> TracePath(int targetId)
                {
                    var path = new List<int>();
                    int cur = targetId;
                    while (cur != asc.StartNodeId && parent.TryGetValue(cur, out int p))
                    {
                        path.Add(cur);
                        cur = p;
                    }
                    return path;
                }

                // Multiple-choice Ascendancy hubs (e.g. PoE 3.30 Scion Reliquarian display cases):
                // Each hub costs 1 Ascendancy point (plus path travel), and its IsMultipleChoiceOption relic costs 0 pts (1 per hub).
                // Store lightweight hub templates here and resolve the exact best relic option per hub per skill in PrepareSkillContext!
                var mcHubs = aNodes.Where(n => n.IsMultipleChoice && dist.ContainsKey(n.Id)).ToList();
                if (mcHubs.Count > 0)
                {
                    var hubEntries = new List<(TreeNodeExport Hub, List<int> Path, List<TreeNodeExport> Options)>();
                    foreach (var hub in mcHubs)
                    {
                        var opts = localAdj[hub.Id]
                            .Select(id => byId[id])
                            .Where(n => n.IsMultipleChoiceOption)
                            .ToList();
                        if (opts.Count > 0)
                            hubEntries.Add((hub, TracePath(hub.Id), opts));
                    }

                    int hc = hubEntries.Count;
                    var seenMcKeys = new HashSet<string>();
                    int maxMask = 1 << Math.Min(hc, 12);
                    var candidateTemplates = new List<(int HubCount, int Cost, MultipleChoiceAscTemplate Tpl)>();

                    // Minimum-point connected Steiner tree on the small non-option ascendancy graph
                    // (uses ring shortcuts between adjacent Reliquarian Display hubs instead of independent spokes from Start!)
                    HashSet<int>? ConnectHubsSteiner(List<int> targetHubIds)
                    {
                        var connected = new HashSet<int> { asc.StartNodeId };
                        var remaining = new HashSet<int>(targetHubIds);
                        while (remaining.Count > 0)
                        {
                            // Multi-source BFS from current connected tree to nearest remaining hub
                            var qS = new Queue<int>();
                            var parS = new Dictionary<int, int>();
                            foreach (int cid in connected)
                            {
                                qS.Enqueue(cid);
                                parS[cid] = -1;
                            }
                            int found = -1;
                            while (qS.Count > 0)
                            {
                                int u = qS.Dequeue();
                                if (remaining.Contains(u)) { found = u; break; }
                                if (byId[u].IsMultipleChoiceOption) continue;
                                foreach (int nb in localAdj[u])
                                {
                                    if (!byId[nb].IsMultipleChoiceOption && !parS.ContainsKey(nb))
                                    {
                                        parS[nb] = u;
                                        qS.Enqueue(nb);
                                    }
                                }
                            }
                            if (found < 0) return null;
                            int curN = found;
                            while (curN >= 0 && !connected.Contains(curN))
                            {
                                connected.Add(curN);
                                curN = parS.TryGetValue(curN, out int pn) ? pn : -1;
                            }
                            remaining.Remove(found);
                        }
                        connected.Remove(asc.StartNodeId);
                        return connected;
                    }

                    for (int mask = 1; mask < maxMask; mask++)
                    {
                        var targetHubIds = new List<int>();
                        var chosenHubs = new List<(TreeNodeExport Hub, List<TreeNodeExport> Options)>();
                        for (int bit = 0; bit < hc && bit < 12; bit++)
                        {
                            if ((mask & (1 << bit)) == 0) continue;
                            targetHubIds.Add(hubEntries[bit].Hub.Id);
                            chosenHubs.Add((hubEntries[bit].Hub, hubEntries[bit].Options));
                        }
                        var union = ConnectHubsSteiner(targetHubIds);
                        if (union is null || union.Count == 0 || union.Count > 8) continue;
                        var sortedBase = union.OrderBy(x => x).ToArray();
                        string key = asc.Name + "|MC|" + string.Join(",", sortedBase);
                        if (!seenMcKeys.Add(key)) continue;
                        candidateTemplates.Add((chosenHubs.Count, sortedBase.Length, new MultipleChoiceAscTemplate
                        {
                            ClassId = cls.ClassId,
                            ClassName = cls.Name,
                            ClassStartIdx = startIdx,
                            AscendClassId = asc.AscendClassId,
                            AscendancyName = asc.Name,
                            BaseNodeIds = sortedBase,
                            BaseNodes = sortedBase.Select(id => byId[id]).ToArray(),
                            Hubs = chosenHubs
                        }));
                    }
                    // Keep maximal hub-count templates (e.g. all 3-hub 8-pt Reliquarian ring layouts!)
                    int maxHubs = candidateTemplates.Count > 0 ? candidateTemplates.Max(t => t.HubCount) : 0;
                    foreach (var t in candidateTemplates.Where(t => t.HubCount >= Math.Max(1, maxHubs - 1)).OrderByDescending(t => t.HubCount).ThenByDescending(t => t.Cost).Take(24))
                        _multiChoiceAscTemplates.Add(t.Tpl);
                    continue;
                }

                var notables = aNodes.Where(n => n.Type == "Notable" && !n.IsMultipleChoiceOption && dist.ContainsKey(n.Id)).ToList();
                var seenKeys = new HashSet<string>();

                var notablePaths = notables.Select(n => (Notable: n, Path: TracePath(n.Id))).ToList();

                void TryAddCombo(List<int> chosenIndices)
                {
                    var union = new HashSet<int>();
                    var nNames = new List<string>();
                    foreach (int idx in chosenIndices)
                    {
                        foreach (int nid in notablePaths[idx].Path) union.Add(nid);
                        nNames.Add(notablePaths[idx].Notable.Name);
                    }
                    if (union.Count == 0 || union.Count > 8) return;

                    var sortedIds = union.OrderBy(x => x).ToArray();
                    string key = asc.Name + "|" + string.Join(",", sortedIds);
                    if (!seenKeys.Add(key)) return;

                    allPaths.Add(new AscendancyPath
                    {
                        ClassId = cls.ClassId,
                        ClassName = cls.Name,
                        ClassStartIdx = startIdx,
                        AscendClassId = asc.AscendClassId,
                        AscendancyName = asc.Name,
                        NodeIds = sortedIds,
                        Nodes = sortedIds.Select(id => byId[id]).ToArray(),
                        NotableNames = nNames.ToArray()
                    });
                }

                int m = notablePaths.Count;
                for (int a = 0; a < m; a++)
                {
                    for (int b = a + 1; b < m; b++)
                    {
                        for (int c = b + 1; c < m; c++)
                        {
                            bool added4 = false;
                            for (int d = c + 1; d < m; d++)
                            {
                                var u = new HashSet<int>(notablePaths[a].Path);
                                u.UnionWith(notablePaths[b].Path);
                                u.UnionWith(notablePaths[c].Path);
                                u.UnionWith(notablePaths[d].Path);
                                if (u.Count <= 8)
                                {
                                    TryAddCombo([a, b, c, d]);
                                    added4 = true;
                                }
                            }
                            if (!added4)
                            {
                                var u3 = new HashSet<int>(notablePaths[a].Path);
                                u3.UnionWith(notablePaths[b].Path);
                                u3.UnionWith(notablePaths[c].Path);
                                if (u3.Count == 8 || u3.Count == 6)
                                    TryAddCombo([a, b, c]);
                            }
                        }
                    }
                }
            }
        }

        return allPaths;
    }

    /// <summary>
    /// PoE 3.x Accuracy Rating -> Hit Chance % against Lv84 Pinnacle Bosses (~2,100 evasion -> ~3,150 acc = 100%).
    /// Used to cap passive Accuracy allocation cleanly at 100% with ZERO over-building.
    /// </summary>
    public static double EstimatePinnacleHitChancePct(double flatAcc, double incAcc, double dex)
    {
        double baseAcc = 180.0 + (dex + 60.0) * 2.0 + flatAcc;
        double totalAcc = baseAcc * (1.0 + Math.Max(0.0, incAcc));
        double raw = 1.25 * totalAcc / (totalAcc + 380.0);
        return Math.Clamp(raw * 100.0, 5.0, 100.0);
    }

    public static double EstimateTotalAccuracy(double flatAcc, double incAcc, double dex)
    {
        double baseAcc = 180.0 + (dex + 60.0) * 2.0 + flatAcc;
        return baseAcc * (1.0 + Math.Max(0.0, incAcc));
    }

    public static double EstimateMaxLife(double flatLife, double incLife)
    {
        // Lv90 base life (~1,130) + typical baseline rare life (~540) + tree flat life
        return (1130.0 + 540.0 + flatLife) * (1.0 + Math.Max(0.0, incLife));
    }

    /// <summary>
    /// Unified analytical EHP surrogate over PoE's real defense basis:
    /// (Life, ES, CI Chaos Immunity, Int->ES, Spell Suppression 0..100%, Evasion, Ghost Dance, Armour,
    /// Iron Reflexes, MoM, Block, Trickster Escape Artist).
    /// Replaces the old 1D IncLife proxy so Eva/ES + 100% Suppression and 15k-30k ES CI emerge
    /// purely from maximizing d(log DPS + lambda * log EHP) / d(points)!
    /// </summary>
    public static double EvaluateAnalyticalEhp(
        bool isCI,
        double flatLife,
        double incLife,
        double incEs,
        double totalInt,
        double totalDex,
        double incArmour,
        double incEvasion,
        double treeSuppress,
        bool hasGhostDance,
        bool hasIronReflexes,
        bool hasMoM,
        bool hasGlancingBlows,
        bool hasMagebane,
        string ascName,
        int gearTier,
        double treeBlockPct = 0.0,
        double treeSpellBlockPct = 0.0,
        double blockCapBonus = 0.0,
        bool hasVersatileCombatant = false,
        bool usesShield = false,
        bool isDualWield = false,
        bool usesStaff = false,
        double maxEleResBonus = 0.0,
        double maxChaosResBonus = 0.0,
        double physTakenAsElePct = 0.0,
        double enduranceMaxBonus = 0.0,
        double lifeRegenPct = 0.0)
    {
        int t = Math.Clamp(gearTier, 0, 3);
        double intEsInc = Math.Max(0.0, totalInt) * 0.002; // +1% inc ES per 5 Int

        double pool;
        if (isCI)
        {
            double baseEs = t >= 3 ? 2750.0 : (t == 2 ? 2150.0 : (t == 1 ? 1650.0 : 1150.0));
            if (ascName.Equals("Trickster", StringComparison.OrdinalIgnoreCase)) baseEs += 520.0;
            else if (ascName.Equals("Occultist", StringComparison.OrdinalIgnoreCase)) baseEs += 220.0;
            else if (ascName.Equals("Hierophant", StringComparison.OrdinalIgnoreCase)) baseEs += 380.0;
            pool = baseEs * (1.0 + Math.Max(0.0, incEs) + intEsInc);
        }
        else
        {
            double life = (1130.0 + 540.0 + t * 50.0 + flatLife) * (1.0 + Math.Max(0.0, incLife));
            double gearEs = hasGhostDance || hasMoM || ascName.Equals("Trickster", StringComparison.OrdinalIgnoreCase)
                ? (550.0 + t * 180.0)
                : 120.0;
            if (ascName.Equals("Trickster", StringComparison.OrdinalIgnoreCase)) gearEs += 380.0;
            double totalEs = gearEs * (1.0 + Math.Max(0.0, incEs) + intEsInc);
            pool = life + (hasMoM ? Math.Min(life * 0.65, totalEs * 0.90) : totalEs * 0.72);
        }

        // Spell Suppression: capped strictly at 100% (0 marginal gain above 100%!)
        double gearSuppress = (incEvasion >= incArmour * 0.85 || hasGhostDance || hasMagebane || ascName is "Trickster" or "Deadeye" or "Pathfinder" or "Warden")
            ? (t >= 2 ? 48.0 : 38.0)
            : 0.0;
        double magebaneSupp = hasMagebane ? Math.Floor(Math.Max(0.0, totalDex) / 15.0) : 0.0;
        double effSupp = Math.Clamp((treeSuppress + gearSuppress + magebaneSupp) / 100.0, 0.0, 1.0);
        double suppMult = 1.0 / (0.50 + 0.50 * (1.0 - 0.50 * effSupp));

        // 3-Channel One-Shot Max Hits (Phys, Ele, Chaos) — prevents Block/Evasion mirage from masking paper max-hit!
        double effArm = hasIronReflexes
            ? (1.0 + Math.Max(0.0, incArmour) + Math.Max(0.0, incEvasion)) * 1.45
            : (1.0 + Math.Max(0.0, incArmour));
        double armMit = Math.Min(0.45, Math.Log(1.0 + effArm) * 0.22);
        double endurCharges = (ascName is "Juggernaut" or "Slayer" or "Chieftain" or "Hierophant" ? 3.0 : 0.0) + Math.Max(0.0, enduranceMaxBonus);
        double endurPdr = Math.Min(0.28, endurCharges * 0.04);
        double eleRes = Math.Clamp(0.75 + Math.Max(0.0, maxEleResBonus) / 100.0, 0.75, 0.90);
        double chaosRes = isCI ? 1.0 : Math.Clamp(0.50 + t * 0.09 + Math.Max(0.0, maxChaosResBonus) / 100.0, 0.25, 0.88);
        double physShift = Math.Clamp((physTakenAsElePct + (t >= 2 ? 12.0 : 6.0)) / 100.0, 0.0, 0.65);

        double physTakenFrac = (1.0 - physShift) * Math.Max(0.20, 1.0 - armMit - endurPdr) + physShift * (1.0 - eleRes);
        double physMaxHit = pool / Math.Max(0.12, physTakenFrac);
        double eleMaxHit = pool / Math.Max(0.08, (1.0 - eleRes) * (1.0 - Math.Min(0.24, endurCharges * 0.04)));
        double chaosMaxHit = isCI ? 1e9 : (pool / Math.Max(0.12, 1.0 - chaosRes));

        // Differentiable Smooth-Min One-Shot Floor (p = 3.0 across Phys=15k, Ele=38k, Chaos=10k PoE reference scales)
        // Multiply by Spell Suppression resilience (halves Phys, Ele, AND Chaos spell hits across ~50% of endgame boss damage!)
        double hPhys = Math.Max(0.15, physMaxHit / 15_000.0);
        double hEle = Math.Max(0.15, eleMaxHit / 38_000.0);
        double oneShotFloor;
        if (isCI)
        {
            oneShotFloor = Math.Pow(0.5 * (Math.Pow(hPhys, -3.0) + Math.Pow(hEle, -3.0)), -1.0 / 3.0);
        }
        else
        {
            double hChaos = Math.Max(0.20, chaosMaxHit / 10_000.0);
            oneShotFloor = Math.Pow((Math.Pow(hPhys, -3.0) + Math.Pow(hEle, -3.0) + Math.Pow(hChaos, -3.0)) / 3.0, -1.0 / 3.0);
        }
        oneShotFloor *= Math.Pow(suppMult, 0.72);

        // True Block / Spell Block + Versatile Combatant + Gladiator Lucky Block + Evasion (Bounded Avoidance A_attr!)
        double baseBlk = usesShield ? 26.0 : (isDualWield ? 20.0 : (usesStaff ? 20.0 : 0.0));
        double baseSpBlk = usesShield ? 25.0 : 0.0; // Tempest Shield (+25% spell block on shield)
        double capBlk = (hasVersatileCombatant ? 65.0 : 75.0) + Math.Max(0.0, blockCapBonus);
        double rawAtkBlk = baseBlk + Math.Max(0.0, treeBlockPct);
        double rawSpBlk = baseSpBlk + Math.Max(0.0, treeSpellBlockPct);

        if (hasGlancingBlows)
        {
            rawAtkBlk = Math.Min(capBlk, rawAtkBlk * 2.0);
            rawSpBlk = Math.Min(capBlk, rawSpBlk * 2.0);
        }
        else if (hasVersatileCombatant && rawAtkBlk > capBlk)
        {
            rawSpBlk += (rawAtkBlk - capBlk) * 2.0;
        }
        double effAtkBlk = Math.Clamp(rawAtkBlk, 0.0, capBlk) / 100.0;
        double effSpBlk = Math.Clamp(rawSpBlk, 0.0, capBlk) / 100.0;

        // Gladiator "More Than Skill" grants Lucky Block (effective = 1 - (1-b)^2) when not using Glancing Blows!
        bool isGlad = ascName.Equals("Gladiator", StringComparison.OrdinalIgnoreCase);
        if (isGlad && !hasGlancingBlows)
        {
            effAtkBlk = 1.0 - (1.0 - effAtkBlk) * (1.0 - effAtkBlk);
            effSpBlk = 1.0 - (1.0 - effSpBlk) * (1.0 - effSpBlk);
        }
        double blkDmgAvoided = hasGlancingBlows ? 0.35 : 1.0; // Glancing Blows still takes 65% of blocked hit!
        double avgBlockAvoid = 0.5 * (effAtkBlk + effSpBlk) * blkDmgAvoided;
        double blockRatio = 1.0 / Math.Max(0.18, 1.0 - avgBlockAvoid);

        double effEva = hasIronReflexes ? 0.0 : (1.0 + Math.Max(0.0, incEvasion) + Math.Max(0.0, totalDex) * 0.002);
        double evaRatio = 1.0 + Math.Min(1.10, Math.Log(1.0 + effEva) * 0.45);
        double rawAvoidRatio = Math.Max(1.0, blockRatio * (0.5 + 0.5 * evaRatio) * (hasGhostDance && !hasIronReflexes ? 1.22 : 1.0));

        // Strictly bounded concave avoidance multiplier A_attr(rho) <= 1.85x (zero 1M EHP mirage!)
        double boundedAvoid = 1.0 + 0.85 * ((rawAvoidRatio - 1.0) / ((rawAvoidRatio - 1.0) + 3.0));
        double regenFactor = 1.0 + Math.Min(0.14, Math.Max(0.0, lifeRegenPct) * 0.025);
        double tricksterMult = ascName.Equals("Trickster", StringComparison.OrdinalIgnoreCase) ? 1.16 : 1.0;

        // Scale to familiar ~22k-80k analytical survivability units so existing objective exponents stay well-calibrated
        return 26_000.0 * oneShotFloor * boundedAvoid * regenFactor * tricksterMult;
    }

    /// <summary>
    /// Pre-projected per-skill tree tensors (1,450 node vectors, 20 aura vectors, ~200 Ascendancy path base vectors).
    /// Computed ONCE per skill (~0.8 ms) and reused across all Stage-1 &amp; Stage-2c multi-basin / pivot / Timeless solves,
    /// eliminating ~85% of redundant CPU matrix projection work!
    /// </summary>
    public sealed class PreparedSkillTreeContext
    {
        internal EvalContextState Context { get; init; } = null!;
        internal HashSet<int>? SkillTypeSet { get; init; }
        internal HashSet<string> GemTagSet { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        internal string SkillNameLower { get; init; } = "";
        internal string SkillBaseNameLower { get; init; } = "";
        internal ModFeatureVec[] NodeVec { get; init; } = Array.Empty<ModFeatureVec>();
        internal List<int> OffensiveTargets { get; init; } = new();
        internal ModFeatureVec[] AuraVecs { get; init; } = Array.Empty<ModFeatureVec>();
        internal (AscendancyPath Path, ModFeatureVec Vec, double BaseDps, double ALife, double AEs, double AEva, double AArm, double ASupp, double ABlock, double ASpellBlock, double AMaxRes)[] AscBaseScores { get; init; }
            = Array.Empty<(AscendancyPath, ModFeatureVec, double, double, double, double, double, double, double, double, double)>();
    }

    private readonly ConcurrentDictionary<string, PreparedSkillTreeContext> _contextMemo = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SolvedTreeResult> _solveMemo = new(StringComparer.Ordinal);

    private static float ComputeResourceElasticityLogDps(TreeNodeExport n, SkillBaseProfile profile)
    {
        if (!profile.HasIntrinsicResourceScaling) return 0f;
        const float minThreshold = 0.08f;
        float dLog = 0f;

        float eLife = profile.LifeDpsElasticity;
        if (MathF.Abs(eLife) >= minThreshold)
            dLog += eLife * ((n.IncLife / 2.20f) + ((n.FlatLife + n.Str * 0.5f) / 1900f));

        float eEs = profile.EsDpsElasticity;
        if (MathF.Abs(eEs) >= minThreshold)
            dLog += eEs * ((n.IncEs + n.Int * 0.002f) / 2.20f);

        float eArm = profile.ArmourDpsElasticity;
        if (MathF.Abs(eArm) >= minThreshold)
            dLog += eArm * (n.IncArmour / 2.00f);

        float eEva = profile.EvasionDpsElasticity;
        if (MathF.Abs(eEva) >= minThreshold)
            dLog += eEva * (n.IncEvasion / 2.00f);

        float eStr = profile.StrDpsElasticity;
        if (MathF.Abs(eStr) >= minThreshold)
            dLog += eStr * (n.Str / 260f);

        float eDex = profile.DexDpsElasticity;
        if (MathF.Abs(eDex) >= minThreshold)
            dLog += eDex * (n.Dex / 260f);

        float eInt = profile.IntDpsElasticity;
        if (MathF.Abs(eInt) >= minThreshold)
            dLog += eInt * (n.Int / 260f);

        return Math.Clamp(dLog, -0.35f, 0.35f);
    }

    public PreparedSkillTreeContext PrepareSkillContext(SkillBaseProfile profile, EvalContextState? context = null)
    {
        var effCtx = context ?? EvalContextState.FromSkillAndTopology(profile);
        string ctxKey = $"{profile.SkillName}|{effCtx.ContextKey}";
        if (_contextMemo.TryGetValue(ctxKey, out var cachedCtx))
            return cachedCtx;

        var skillTypeSet = profile.SkillTypes.Count > 0 ? new HashSet<int>(profile.SkillTypes) : null;
        var gemTagSet = new HashSet<string>(profile.GemTags, StringComparer.OrdinalIgnoreCase);
        string skillNameLower = profile.SkillName.Trim().ToLowerInvariant();
        int ofIdx = skillNameLower.IndexOf(" of ", StringComparison.Ordinal);
        string skillBaseNameLower = ofIdx > 0 ? skillNameLower[..ofIdx] : skillNameLower;

        uint modFlags = effCtx.EffectiveModFlags;
        uint kwFlags = effCtx.EffectiveKwFlags;
        var conds = effCtx.Conditions;
        var stats = effCtx.Stats;
        bool usesShield = effCtx.UsesShield;
        bool isDw = effCtx.IsDualWield;
        bool usesStaff = effCtx.UsesStaff;

        var minionNodeLogDps = profile.IsMinion
            ? AlgebraicSolverAdapter.BuildMinionPassiveLogDpsMap(AlgebraicCategory, profile)
            : null;

        var nodeVec = new ModFeatureVec[_mainNodes.Length];
        var nodeHasOffense = new bool[_mainNodes.Length];
        for (int i = 0; i < _mainNodes.Length; i++)
        {
            var n = _mainNodes[i];
            var bv = n.BaseVec;
            float resLogDps = ComputeResourceElasticityLogDps(n, profile);
            if (minionNodeLogDps is not null && minionNodeLogDps.TryGetValue(n.Id, out float mLog))
                resLogDps += mLog;
            if (profile.IsMinion)
            {
                // Two-actor fiber isolation: player-only tree offense does not scale minion DPS;
                // project strictly the minion fiber + aura effect onto nodeVec[i].
                if (MathF.Abs(resLogDps) <= 1e-4f && bv.IncAuraEffect <= 1e-4f) continue;
                var mv = new ModFeatureVec
                {
                    IncAuraEffect = bv.IncAuraEffect,
                    LogMoreHitGeneric = resLogDps,
                    LogMoreAilmentGeneric = profile.IsDoT ? resLogDps : 0f
                };
                nodeVec[i] = mv;
                nodeHasOffense[i] = !mv.IsZeroOffense();
                continue;
            }
            if (n.Deltas.Count == 0 && bv.IsZeroOffense() && MathF.Abs(resLogDps) <= 1e-4f) continue;
            var v = ModFeatureTable.ResolveTaggedVecForSkill(
                in bv, n.Deltas, modFlags, kwFlags,
                skillTypeSet, gemTagSet, skillNameLower, skillBaseNameLower,
                conds, in stats);
            if (MathF.Abs(resLogDps) > 1e-4f)
            {
                v.LogMoreHitGeneric += resLogDps;
                if (profile.IsDoT) v.LogMoreAilmentGeneric += resLogDps;
            }
            nodeVec[i] = v;
            nodeHasOffense[i] = !v.IsZeroOffense();
        }

        var offensiveTargets = new List<int>(_notableAndKeystoneIndices.Length);
        foreach (int idx in _notableAndKeystoneIndices)
        {
            if (nodeHasOffense[idx]) offensiveTargets.Add(idx);
        }

        var auraVecs = new ModFeatureVec[_auras.Count];
        for (int i = 0; i < _auras.Count; i++)
        {
            var a = _auras[i];
            var abv = a.BaseVec;
            auraVecs[i] = ModFeatureTable.ResolveTaggedVecForSkill(
                in abv, a.Deltas, modFlags, kwFlags,
                skillTypeSet, gemTagSet, skillNameLower, skillBaseNameLower,
                conds, in stats);
        }

        var midRef = new ModFeatureVec
        {
            IncGeneric = 1.80f,
            IncSpeed = 0.25f,
            IncCrit = profile.IsDoT ? 0f : 1.00f,
            CritMulti = profile.IsDoT ? 0f : 0.60f
        };
        var ascList = new List<(AscendancyPath, ModFeatureVec, double, double, double, double, double, double, double, double, double)>(_ascendancyPaths.Count + _multiChoiceAscTemplates.Count * 2);

        (AscendancyPath, ModFeatureVec, double, double, double, double, double, double, double, double, double) ScoreAscPath(AscendancyPath ap)
        {
            var av = new ModFeatureVec();
            double aLife = 0, aEs = 0, aEva = 0, aArm = 0, aSupp = 0, aBlock = 0, aSpBlock = 0, aMaxRes = 0;
            // Activate ascendancy-native charge conditions cleanly. Only feed explicit stat-stacking profiles
            // into Ascendancy PerStat deltas so default generic Str/Int doesn't selectively inflate a single
            // stat-crit Ascendancy (e.g. Righteous Providence) over unmodeled Ascendancy mechanics (Tailwind/Polymath/Far Shot).
            var ascConds = conds;
            if (ap.AscendancyName is "Assassin" or "Occultist" or "Hierophant") ascConds |= ConditionTokens.HasPowerChg;
            if (ap.AscendancyName is "Slayer" or "Raider" or "Trickster" or "Gladiator" or "Warden") ascConds |= ConditionTokens.HasFrenzyChg;
            if (ap.AscendancyName is "Juggernaut" or "Slayer" or "Chieftain" or "Hierophant") ascConds |= ConditionTokens.HasEndurChg;
            bool isExplicitStacker = stats.Str >= 600f || stats.Dex >= 600f || stats.Int >= 850f || stats.Omni >= 400f || stats.Mana >= 3000f;
            var ascStats = isExplicitStacker ? stats : default;
            double grantedTriggerMult = 1.0;
            foreach (var an in ap.Nodes)
            {
                var anbv = an.BaseVec;
                ModFeatureVec rv;
                float ascResLog = ComputeResourceElasticityLogDps(an, profile);
                if (minionNodeLogDps is not null && minionNodeLogDps.TryGetValue(an.Id, out float ascMLog))
                    ascResLog += ascMLog;
                if (profile.IsMinion)
                {
                    rv = new ModFeatureVec
                    {
                        IncAuraEffect = anbv.IncAuraEffect,
                        LogMoreHitGeneric = ascResLog,
                        LogMoreAilmentGeneric = profile.IsDoT ? ascResLog : 0f
                    };
                }
                else
                {
                    rv = ModFeatureTable.ResolveTaggedVecForSkill(
                        in anbv, an.Deltas, modFlags, kwFlags,
                        skillTypeSet, gemTagSet, skillNameLower, skillBaseNameLower,
                        ascConds, in ascStats);
                    if (MathF.Abs(ascResLog) > 1e-4f)
                    {
                        rv.LogMoreHitGeneric += ascResLog;
                        if (profile.IsDoT) rv.LogMoreAilmentGeneric += ascResLog;
                    }
                    // Systemic bonus for Ascendancy nodes granting an inbuilt triggered skill (e.g. Reliquarian: Starcaller -> TriggeredStarfall)
                    // on Melee Attack hit drivers so PoB's native FullDPS evaluates the triggered synergy!
                    if (!string.IsNullOrEmpty(an.GrantedTriggerSkillId) && profile.IsAttack && profile.IsMelee && !profile.IsDoT)
                    {
                        double speedBonus = Math.Clamp(profile.BaseSpeed / 1.4, 1.0, 2.2);
                        grantedTriggerMult *= 1.40 * Math.Pow(speedBonus, 0.35);
                    }
                }
                av.AddInPlace(in rv);
                aLife += an.IncLife;
                aEs += an.IncEs;
                aEva += an.IncEvasion;
                aArm += an.IncArmour;
                aSupp += an.SpellSuppress;
                aBlock += an.GetEffectiveBlock(usesShield, isDw, usesStaff);
                aSpBlock += an.GetEffectiveSpellBlock(usesShield, usesStaff);
                aMaxRes += an.AvgMaxEleRes;
            }
            var combined = midRef;
            combined.AddInPlace(in av);
            var (dps, _) = MatrixBuildScreener.EvaluateVector(profile, in combined, ZeroDummyBaseline, 0, 0);
            dps *= grantedTriggerMult;
            if ((av.Flags & FeatureFlags.GlassCannon) != 0)
                dps *= 0.84;
            return (ap, av, dps, aLife, aEs, aEva, aArm, aSupp, aBlock, aSpBlock, aMaxRes);
        }

        for (int i = 0; i < _ascendancyPaths.Count; i++)
            ascList.Add(ScoreAscPath(_ascendancyPaths[i]));

        // Dynamically resolve multiple-choice Ascendancy templates (e.g. PoE 3.30 Scion Reliquarian) for this exact skill:
        // Pick the #1 highest-scoring relic option per display hub (O(options) per hub, zero combinatorial explosion!)
        // AND if any hub contains a GrantedTriggerSkillId relic (e.g. Starcaller 54928), also emit a trigger-focused variant!
        foreach (var tpl in _multiChoiceAscTemplates)
        {
            var bestOpts = new List<TreeNodeExport>(tpl.Hubs.Count);
            var trigOpts = new List<TreeNodeExport>(tpl.Hubs.Count);
            bool hasDistinctTriggerVariant = false;

            foreach (var (hub, options) in tpl.Hubs)
            {
                TreeNodeExport bestOpt = options[0];
                double bestOptScore = double.NegativeInfinity;
                TreeNodeExport? bestTrigOpt = null;
                double bestTrigScore = double.NegativeInfinity;

                foreach (var opt in options)
                {
                    var probePath = new AscendancyPath
                    {
                        ClassId = tpl.ClassId,
                        ClassName = tpl.ClassName,
                        ClassStartIdx = tpl.ClassStartIdx,
                        AscendClassId = tpl.AscendClassId,
                        AscendancyName = tpl.AscendancyName,
                        NodeIds = [opt.Id],
                        Nodes = [opt],
                        NotableNames = [opt.Name]
                    };
                    var sc = ScoreAscPath(probePath);
                    double totalScore = sc.Item3 * (1.0 + sc.Item4 * 0.45 + sc.Item5 * 0.35 + sc.Item8 * 0.008 + sc.Item11 * 0.04);
                    if (totalScore > bestOptScore)
                    {
                        bestOptScore = totalScore;
                        bestOpt = opt;
                    }
                    if (!string.IsNullOrEmpty(opt.GrantedTriggerSkillId) && profile.IsAttack && profile.IsMelee && !profile.IsDoT)
                    {
                        if (totalScore > bestTrigScore)
                        {
                            bestTrigScore = totalScore;
                            bestTrigOpt = opt;
                        }
                    }
                }
                bestOpts.Add(bestOpt);
                if (bestTrigOpt is not null && bestTrigOpt.Id != bestOpt.Id)
                {
                    trigOpts.Add(bestTrigOpt);
                    hasDistinctTriggerVariant = true;
                }
                else
                {
                    trigOpts.Add(bestOpt);
                }
            }

            AscendancyPath MaterializeMc(List<TreeNodeExport> chosenOpts)
            {
                var ids = tpl.BaseNodeIds.Concat(chosenOpts.Select(o => o.Id)).Distinct().OrderBy(x => x).ToArray();
                var nodes = tpl.BaseNodes.Concat(chosenOpts).DistinctBy(n => n.Id).OrderBy(n => n.Id).ToArray();
                return new AscendancyPath
                {
                    ClassId = tpl.ClassId,
                    ClassName = tpl.ClassName,
                    ClassStartIdx = tpl.ClassStartIdx,
                    AscendClassId = tpl.AscendClassId,
                    AscendancyName = tpl.AscendancyName,
                    NodeIds = ids,
                    Nodes = nodes,
                    NotableNames = chosenOpts.Select(o => o.Name).ToArray()
                };
            }

            ascList.Add(ScoreAscPath(MaterializeMc(bestOpts)));
            if (hasDistinctTriggerVariant)
                ascList.Add(ScoreAscPath(MaterializeMc(trigOpts)));
        }

        var ascBase = ascList.ToArray();

        var ctxOut = new PreparedSkillTreeContext
        {
            Context = effCtx,
            SkillTypeSet = skillTypeSet,
            GemTagSet = gemTagSet,
            SkillNameLower = skillNameLower,
            SkillBaseNameLower = skillBaseNameLower,
            NodeVec = nodeVec,
            OffensiveTargets = offensiveTargets,
            AuraVecs = auraVecs,
            AscBaseScores = ascBase
        };
        _contextMemo[ctxKey] = ctxOut;
        return ctxOut;
    }

    public SolvedTreeResult SolveBestTreeForSkill(
        SkillBaseProfile profile,
        bool buildAccuracy = true,
        bool buildClear = true,
        bool buildEhp = true,
        TreeSolveDirective? directive = null,
        PreparedSkillTreeContext? prepared = null,
        EvalContextState? context = null)
    {
        // Strict Spell Safety: Build Accuracy is a mathematical no-op for non-Attack skills!
        bool effBuildAccuracy = buildAccuracy && profile.IsAttack;
        var dir = directive ?? new TreeSolveDirective();
        var effCtx = context
            ?? prepared?.Context
            ?? EvalContextState.FromSkillAndTopology(
                profile,
                gearTier: dir.GearTier,
                isCi: dir.ForceDefenseProfile.Equals("CI_ES", StringComparison.OrdinalIgnoreCase) || dir.ScalingAxis.Equals("EsToDmg", StringComparison.OrdinalIgnoreCase),
                scalingAxis: dir.ScalingAxis);

        string akKey = dir.AnchorKeystones is { Count: > 0 } ? string.Join(",", dir.AnchorKeystones) : "";
        string cKey = dir.Constraints is { HasAny: true, ApplyToNextDraft: true } ? dir.Constraints.Signature : "";
        string jKey = string.IsNullOrEmpty(dir.LiveJacobianKey) ? "" : dir.LiveJacobianKey;
        string solveKey = $"{profile.SkillName}|{effCtx.ContextKey}|{(effBuildAccuracy ? 1 : 0)}|{(buildClear ? 1 : 0)}|{(buildEhp ? 1 : 0)}|{akKey}|{dir.ScalingAxis}|{dir.ForceDefenseProfile}|{dir.TimelessConqueror}|{(dir.PreferShieldBlock ? 1 : 0)}|{(dir.PreferBrandLoop ? 1 : 0)}|{(dir.PreferTotemProxy ? 1 : 0)}|{dir.PreferredAscendancy}|{dir.GearTier}|{(dir.StrictAscendancy ? 1 : 0)}|{(dir.ForbidShieldKeystones ? 1 : 0)}|{cKey}|{jKey}";
        if (_solveMemo.TryGetValue(solveKey, out var cachedSolve))
            return cachedSolve;

        // Re-project tree context automatically whenever EvalContextState changed (e.g. Sword vs Claw, 2H vs DW vs Shield!)
        var ctx = (prepared is not null && string.Equals(prepared.Context.ContextKey, effCtx.ContextKey, StringComparison.Ordinal))
            ? prepared
            : PrepareSkillContext(profile, effCtx);

        var skillTypeSet = ctx.SkillTypeSet;
        var gemTagSet = ctx.GemTagSet;
        string skillNameLower = ctx.SkillNameLower;
        string skillBaseNameLower = ctx.SkillBaseNameLower;
        var nodeVec = ctx.NodeVec;
        var auraVecs = ctx.AuraVecs;
        var offensiveTargets = ctx.OffensiveTargets;

        // Score pre-projected 8-point Ascendancy paths under current directive & 3-channel Survivability objective
        var scoredAsc = new List<(AscendancyPath Path, ModFeatureVec Vec, double Score)>(ctx.AscBaseScores.Length);
        bool forbidCiForLifeSkill = profile.LifeDpsElasticity >= 0.25f
            && !dir.ForceDefenseProfile.Equals("CI_ES", StringComparison.OrdinalIgnoreCase);
        bool wantCiBasin = !forbidCiForLifeSkill
            && (dir.ForceDefenseProfile.Equals("CI_ES", StringComparison.OrdinalIgnoreCase)
                || dir.ScalingAxis.Equals("EsToDmg", StringComparison.OrdinalIgnoreCase));
        bool wantLowLifeBasin = dir.ForceDefenseProfile.Equals("LowLife_ES", StringComparison.OrdinalIgnoreCase);
        bool wantWardBasin = dir.ForceDefenseProfile.Equals("Ward", StringComparison.OrdinalIgnoreCase);
        bool wantMaxBlockBasin = dir.ForceDefenseProfile.Equals("MaxBlock", StringComparison.OrdinalIgnoreCase)
            || dir.ForceDefenseProfile.Equals("Block", StringComparison.OrdinalIgnoreCase);
        bool wantMaxResBasin = dir.ForceDefenseProfile.Equals("MaxRes", StringComparison.OrdinalIgnoreCase);
        bool canBlockTopology = !dir.ForbidShieldKeystones && (effCtx.UsesShield || effCtx.UsesStaff || effCtx.IsDualWield);

        for (int i = 0; i < ctx.AscBaseScores.Length; i++)
        {
            var (ap, av, baseDps, aLife, aEs, aEva, aArm, aSupp, aBlock, aSpBlock, aMaxRes) = ctx.AscBaseScores[i];
            if (dir.StrictAscendancy && !string.IsNullOrWhiteSpace(dir.PreferredAscendancy)
                && !ap.AscendancyName.Equals(dir.PreferredAscendancy, StringComparison.OrdinalIgnoreCase))
                continue;

            double dps = baseDps;
            if (dir.LiveNodePullbackWeights is { Count: > 0 })
            {
                double ascPull = 0.0;
                foreach (var n in ap.Nodes)
                    if (dir.LiveNodePullbackWeights.TryGetValue(n.Id, out double lw)) ascPull += lw;
                if (Math.Abs(ascPull) > 1e-4)
                    dps *= Math.Exp(Math.Clamp(ascPull * 0.35, -0.35, 0.45));
            }

            double ascDefMult = 1.0;
            if (buildEhp)
            {
                double ascEhp = EvaluateAnalyticalEhp(
                    wantCiBasin, 0, 1.0 + aLife, 1.0 + aEs, 180, 180,
                    0.5 + aArm, 0.5 + aEva, aSupp,
                    hasGhostDance: false, hasIronReflexes: false, hasMoM: false, hasGlancingBlows: false, hasMagebane: false,
                    ap.AscendancyName, dir.GearTier,
                    treeBlockPct: wantMaxBlockBasin ? aBlock + 36.0 : aBlock,
                    treeSpellBlockPct: wantMaxBlockBasin ? aSpBlock + 24.0 : aSpBlock,
                    usesShield: effCtx.UsesShield, isDualWield: effCtx.IsDualWield, usesStaff: effCtx.UsesStaff,
                    maxEleResBonus: wantMaxResBasin ? aMaxRes + 6.0 : aMaxRes);
                ascDefMult = Math.Pow(Math.Clamp(ascEhp / 24_000.0, 0.55, 3.20), 0.40);
            }

            if (!string.IsNullOrWhiteSpace(dir.PreferredAscendancy)
                && ap.AscendancyName.Equals(dir.PreferredAscendancy, StringComparison.OrdinalIgnoreCase))
                dps *= 1.65;
            if (wantCiBasin && ap.AscendancyName is "Trickster")
                dps *= 2.35;
            else if ((wantCiBasin || wantLowLifeBasin) && ap.AscendancyName is "Occultist" or "Hierophant" or "Inquisitor" or "Trickster")
                dps *= 1.85;
            if (wantWardBasin && ap.AscendancyName is "Pathfinder" or "Saboteur" or "Ascendant" or "Deadeye" or "Trickster")
                dps *= 1.45;
            if (wantMaxBlockBasin && ap.AscendancyName is "Gladiator" or "Necromancer" or "Guardian" or "Champion")
                dps *= 1.55;
            if (wantMaxResBasin && ap.AscendancyName is "Chieftain" or "Juggernaut" or "Champion" or "Inquisitor")
                dps *= 1.45;
            if (dir.ForceDefenseProfile.Equals("EvasionES", StringComparison.OrdinalIgnoreCase)
                && ap.AscendancyName is "Trickster" or "Deadeye" or "Pathfinder" or "Warden")
                dps *= 1.50;
            if (dir.ScalingAxis.Equals("Str", StringComparison.OrdinalIgnoreCase) && ap.ClassName is "Marauder" or "Templar")
                dps *= 1.25;
            else if (dir.ScalingAxis.Equals("Dex", StringComparison.OrdinalIgnoreCase) && ap.ClassName is "Ranger" or "Shadow")
                dps *= 1.25;
            else if (dir.ScalingAxis.Equals("Int", StringComparison.OrdinalIgnoreCase) && ap.ClassName is "Witch" or "Shadow" or "Templar")
                dps *= 1.25;
            else if (dir.ScalingAxis.Equals("Omni", StringComparison.OrdinalIgnoreCase) && ap.ClassName is "Ranger" or "Shadow" or "Duelist")
                dps *= 1.18;
            else if (dir.ScalingAxis.Equals("Mana", StringComparison.OrdinalIgnoreCase) && ap.AscendancyName.Equals("Hierophant", StringComparison.OrdinalIgnoreCase))
                dps *= 1.40;
            else if (dir.ScalingAxis.Equals("PowerCharge", StringComparison.OrdinalIgnoreCase) && ap.AscendancyName is "Occultist" or "Assassin" or "Hierophant" or "Trickster")
                dps *= 1.35;
            else if (dir.ScalingAxis.Equals("ArmourStack", StringComparison.OrdinalIgnoreCase) && ap.AscendancyName is "Champion" or "Juggernaut" or "Chieftain")
                dps *= 1.35;
            if (dir.PreferBrandLoop && ap.AscendancyName is "Hierophant" or "Inquisitor" or "Elementalist" or "Saboteur")
                dps *= 1.15;
            if (dir.PreferTotemProxy && ap.AscendancyName.Equals("Hierophant", StringComparison.OrdinalIgnoreCase))
                dps *= 1.35;

            scoredAsc.Add((ap, av, dps * ascDefMult));
        }

        bool isConstrainedDirective = !string.IsNullOrWhiteSpace(dir.ForceDefenseProfile)
            || !string.IsNullOrWhiteSpace(dir.ScalingAxis)
            || !string.IsNullOrWhiteSpace(dir.TimelessConqueror)
            || dir.AnchorKeystones is { Count: > 0 };
        int maxAscToSolve = isConstrainedDirective ? 2 : (profile.HasIntrinsicResourceScaling ? 6 : 4);

        var topCandidates = new List<(AscendancyPath Path, ModFeatureVec Vec)>(maxAscToSolve);
        var usedAscendancies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in scoredAsc.OrderByDescending(x => x.Score))
        {
            if (usedAscendancies.Add(item.Path.AscendancyName))
            {
                topCandidates.Add((item.Path, item.Vec));
                if (topCandidates.Count >= maxAscToSolve) break;
            }
        }
        if (topCandidates.Count == 0 && scoredAsc.Count > 0)
            topCandidates.Add((scoredAsc[0].Path, scoredAsc[0].Vec));

        // 4. Multi-Basin Steiner-Tree Solve: evaluate Standard Life, CI_ES, True Max-Block (convex cap attractor!),
        //    and Max-Res basins under the unified DPS * Survivability^lambda objective!
        SolvedTreeResult? bestResult = null;
        double bestOverallScore = -1.0;

        foreach (var (ascPath, ascVec) in topCandidates)
        {
            bool testLifeBasin = !wantCiBasin && !wantMaxBlockBasin && !wantMaxResBasin;
            bool testCiBasin = !forbidCiForLifeSkill
                && (wantCiBasin
                    || (buildEhp && dir.GearTier >= 2 && string.IsNullOrWhiteSpace(dir.ForceDefenseProfile)
                        && ascPath.AscendancyName is "Trickster" or "Occultist" or "Hierophant"));
            bool testMaxBlockBasin = wantMaxBlockBasin
                || (buildEhp && !wantCiBasin && canBlockTopology && string.IsNullOrWhiteSpace(dir.ForceDefenseProfile)
                    && ascPath.AscendancyName is "Gladiator" or "Necromancer" or "Guardian" or "Champion" or "Juggernaut");
            bool testMaxResBasin = wantMaxResBasin
                || (buildEhp && !wantCiBasin && string.IsNullOrWhiteSpace(dir.ForceDefenseProfile)
                    && ascPath.AscendancyName is "Chieftain" or "Juggernaut");

            void EvaluateBasin(bool ci, bool maxBlk, bool maxRes)
            {
                var res = BuildConnectedTreeForAscendancy(
                    profile, ascPath, in ascVec, nodeVec, offensiveTargets, auraVecs,
                    effBuildAccuracy, buildClear, buildEhp, dir, effCtx,
                    isCiBasin: ci, isMaxBlockBasin: maxBlk, isMaxResBasin: maxRes,
                    skillTypeSet, gemTagSet, skillNameLower, skillBaseNameLower);
                double survMult = ci && dir.ScalingAxis.Equals("EsToDmg", StringComparison.OrdinalIgnoreCase)
                    ? Math.Pow(Math.Clamp(res.AnalyticalEhp / 22_000.0, 0.60, 4.50), 1.15)
                        * (ascPath.AscendancyName.Equals("Trickster", StringComparison.OrdinalIgnoreCase) ? 1.35 : 1.0)
                    : (buildEhp ? Math.Pow(Math.Clamp(res.AnalyticalEhp / 22_000.0, 0.45, 2.80), 0.34) : 1.0);
                double glassFactor = (buildEhp && (ascVec.Flags & FeatureFlags.GlassCannon) != 0) ? 0.85 : 1.0;
                double clearAscFactor = (buildClear && ascPath.AscendancyName is "Occultist" or "Deadeye" or "Gladiator" or "Pathfinder" or "Trickster") ? 1.06 : 1.0;
                double overall = res.EstimatedDps * survMult * glassFactor * clearAscFactor;
                if (overall > bestOverallScore)
                {
                    bestOverallScore = overall;
                    bestResult = res;
                }
            }

            if (testLifeBasin) EvaluateBasin(ci: false, maxBlk: false, maxRes: false);
            if (testCiBasin) EvaluateBasin(ci: true, maxBlk: false, maxRes: false);
            if (testMaxBlockBasin) EvaluateBasin(ci: false, maxBlk: true, maxRes: false);
            if (testMaxResBasin) EvaluateBasin(ci: false, maxBlk: false, maxRes: true);
        }

        if (bestResult is not null)
            _solveMemo[solveKey] = bestResult;
        return bestResult!;
    }

    private SolvedTreeResult BuildConnectedTreeForAscendancy(
        SkillBaseProfile profile,
        AscendancyPath ascPath,
        in ModFeatureVec ascVec,
        ModFeatureVec[] nodeVec,
        List<int> offensiveTargets,
        ModFeatureVec[] auraVecs,
        bool buildAccuracy,
        bool buildClear,
        bool buildEhp,
        TreeSolveDirective directive,
        EvalContextState effCtx,
        bool isCiBasin,
        bool isMaxBlockBasin,
        bool isMaxResBasin,
        HashSet<int>? skillTypeSet,
        HashSet<string> gemTagSet,
        string skillNameLower,
        string skillBaseNameLower)
    {
        int nCount = _mainNodes.Length;
        var allocated = new bool[nCount];
        var allocList = new List<int>(MainPassiveBudget + 16);
        var dist = new int[nCount];
        var parent = new int[nCount];
        var bfsQueue = new int[nCount];

        allocated[ascPath.ClassStartIdx] = true;
        int pointsUsed = 0;

        bool ctxUsesShield = !directive.ForbidShieldKeystones && effCtx.UsesShield;
        bool ctxIsDualWield = effCtx.IsDualWield;
        bool ctxUsesStaff = effCtx.UsesStaff;

        var curVec = ascVec;
        double curIncLife = ascPath.Nodes.Sum(x => (double)x.IncLife);
        double curFlatLife = ascPath.Nodes.Sum(x => (double)x.FlatLife);
        double curFlatAcc = ascPath.Nodes.Sum(x => (double)x.FlatAcc);
        double curIncAcc = ascPath.Nodes.Sum(x => (double)x.IncAcc);
        double curStr = ascPath.Nodes.Sum(x => (double)x.Str);
        double curDex = ascPath.Nodes.Sum(x => (double)x.Dex);
        double curInt = ascPath.Nodes.Sum(x => (double)x.Int);
        double curArm = ascPath.Nodes.Sum(x => (double)x.IncArmour);
        double curEva = ascPath.Nodes.Sum(x => (double)x.IncEvasion);
        double curEs = ascPath.Nodes.Sum(x => (double)x.IncEs);
        double curSupp = ascPath.Nodes.Sum(x => (double)x.SpellSuppress);
        double curResEff = ascPath.Nodes.Sum(x => (double)x.ManaResEff);
        double curBlock = ascPath.Nodes.Sum(x => (double)x.GetEffectiveBlock(ctxUsesShield, ctxIsDualWield, ctxUsesStaff));
        double curSpellBlock = ascPath.Nodes.Sum(x => (double)x.GetEffectiveSpellBlock(ctxUsesShield, ctxUsesStaff));
        double curBlockMax = ascPath.Nodes.Sum(x => (double)x.BlockChanceMax);
        double curMaxEleRes = ascPath.Nodes.Sum(x => (double)x.AvgMaxEleRes);
        double curMaxChaosRes = ascPath.Nodes.Sum(x => (double)x.MaxChaosRes);
        double curPhysTakenAs = ascPath.Nodes.Sum(x => (double)x.PhysTakenAsEle);
        double curEndurMax = ascPath.Nodes.Sum(x => (double)x.EnduranceMax);
        double curRegenPct = ascPath.Nodes.Sum(x => (double)x.LifeRegenPct);
        var pickedNotables = new List<string>(ascPath.NotableNames);
        var allocatedKeystones = new List<string>();
        var allocatedNotableSet = new HashSet<string>(ascPath.NotableNames, StringComparer.OrdinalIgnoreCase);
        var allocatedGroupIds = new HashSet<int>();
        var masterySelections = new Dictionary<int, int>();
        var masteryDescriptions = new List<string>();
        var socketedJewels = new Dictionary<int, string>();

        // Initialize distance forest from class start
        Array.Fill(dist, int.MaxValue);
        Array.Fill(parent, -1);

        void ExpandBfsFrom(ReadOnlySpan<int> seeds)
        {
            int head = 0, tail = 0;
            for (int s = 0; s < seeds.Length; s++)
            {
                int idx = seeds[s];
                dist[idx] = 0;
                parent[idx] = -1;
                bfsQueue[tail++] = idx;
            }
            while (head < tail)
            {
                int u = bfsQueue[head++];
                int du = dist[u] + 1;
                var nbs = _adj[u];
                for (int k = 0; k < nbs.Length; k++)
                {
                    int v = nbs[k];
                    if (du < dist[v])
                    {
                        dist[v] = du;
                        parent[v] = u;
                        bfsQueue[tail++] = v;
                    }
                }
            }
        }

        var pathSeeds = new List<int>(24);
        void CommitPathTo(int targetIdx)
        {
            pathSeeds.Clear();
            int cur = targetIdx;
            while (cur >= 0 && !allocated[cur])
            {
                allocated[cur] = true;
                allocList.Add(cur);
                pathSeeds.Add(cur);
                pointsUsed++;
                var nd = _mainNodes[cur];
                curVec.AddInPlace(in nodeVec[cur]);
                curIncLife += nd.IncLife;
                curFlatLife += nd.FlatLife;
                curFlatAcc += nd.FlatAcc;
                curIncAcc += nd.IncAcc;
                curStr += nd.Str;
                curDex += nd.Dex;
                curInt += nd.Int;
                curArm += nd.IncArmour;
                curEva += nd.IncEvasion;
                curEs += nd.IncEs;
                curSupp += nd.SpellSuppress;
                curResEff += nd.ManaResEff;
                curBlock += nd.GetEffectiveBlock(ctxUsesShield, ctxIsDualWield, ctxUsesStaff);
                curSpellBlock += nd.GetEffectiveSpellBlock(ctxUsesShield, ctxUsesStaff);
                curBlockMax += nd.BlockChanceMax;
                curMaxEleRes += nd.AvgMaxEleRes;
                curMaxChaosRes += nd.MaxChaosRes;
                curPhysTakenAs += nd.PhysTakenAsEle;
                curEndurMax += nd.EnduranceMax;
                curRegenPct += nd.LifeRegenPct;
                if (nd.Type == "Notable")
                {
                    pickedNotables.Add(nd.Name);
                    allocatedNotableSet.Add(nd.Name);
                    if (nd.GroupId > 0) allocatedGroupIds.Add(nd.GroupId);
                }
                else if (nd.Type == "Keystone")
                {
                    pickedNotables.Add(nd.Name);
                    allocatedKeystones.Add(nd.Name);
                }
                cur = parent[cur];
            }
            if (pathSeeds.Count > 0)
                ExpandBfsFrom(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(pathSeeds));
        }

        bool TryAnchorKeystone(string keystoneName, int maxTravelPts)
        {
            if (!_keystoneIdxByName.TryGetValue(keystoneName, out int kIdx)) return false;
            if (allocated[kIdx]) return true;
            int d = dist[kIdx];
            if (d <= 0 || d > maxTravelPts || pointsUsed + d > MainPassiveBudget) return false;
            CommitPathTo(kIdx);
            return true;
        }

        ExpandBfsFrom([ascPath.ClassStartIdx]);

        // Phase A: Unified Differentiable Defensive EHP Backbone (replaces 1D IncLife proxy!)
        // In CI_ES basin: anchors Chaos Inoculation + maximizes d(log EHP_CI) / d(pts) over ES + Int!
        // In Life / Eva-ES basin: maximizes d(log EHP) / d(pts) over Life + Spell Suppression (up to 100%) + Eva/ES + Armour!
        bool hasChaosInoculation = false;
        if (isCiBasin)
        {
            hasChaosInoculation = TryAnchorKeystone("Chaos Inoculation", maxTravelPts: 24);
            if (hasChaosInoculation)
                TryAnchorKeystone("Wicked Ward", maxTravelPts: 10);
        }

        int phaseAMaxPts = buildEhp ? MaxDefensePhasePoints : 24;
        var phaseACandidates = hasChaosInoculation
            ? _esNotableIndices
            : (isMaxBlockBasin ? _defenseNotableIndices.Concat(_blockNotableIndices).Distinct().ToArray()
                : (isMaxResBasin ? _defenseNotableIndices.Concat(_maxResNotableIndices).Distinct().ToArray()
                    : _defenseNotableIndices));
        bool preferEvaSupp = !isMaxBlockBasin && !isMaxResBasin && (
            ascPath.ClassName is "Shadow" or "Ranger" or "Duelist"
            || directive.ForceDefenseProfile is "EvasionES" or "Evasion");

        // Convex Cap-Attractor Phase A0: True Max-Block (no Glancing Blows!) or High Max-Res lookahead allocation!
        bool hasVersatileCombatant = false;
        if (isMaxBlockBasin && !hasChaosInoculation && (ctxUsesShield || ctxIsDualWield || ctxUsesStaff))
        {
            double baseAtkBlk = ctxUsesShield ? 26.0 : 20.0;
            double baseSpBlk = ctxUsesShield ? 25.0 : 0.0;
            int blkBudget = Math.Min(phaseAMaxPts - 14, pointsUsed + 24);
            while (pointsUsed < blkBudget)
            {
                double capNow = 75.0 + curBlockMax;
                if (baseAtkBlk + curBlock >= capNow - 2.0 && (baseSpBlk + curSpellBlock >= capNow - 6.0 || hasVersatileCombatant))
                    break;
                int bestBlkIdx = -1;
                double bestBlkScore = 0.0;
                int maxSpend = Math.Min(12, blkBudget - pointsUsed);
                foreach (int idx in _blockNotableIndices)
                {
                    if (allocated[idx]) continue;
                    int d = dist[idx];
                    if (d <= 0 || d > maxSpend) continue;
                    double pBlk = 0, pSpBlk = 0, pMax = 0, pLife = 0;
                    int cur = idx;
                    while (cur >= 0 && !allocated[cur])
                    {
                        var nd = _mainNodes[cur];
                        pBlk += nd.GetEffectiveBlock(ctxUsesShield, ctxIsDualWield, ctxUsesStaff);
                        pSpBlk += nd.GetEffectiveSpellBlock(ctxUsesShield, ctxUsesStaff);
                        pMax += nd.BlockChanceMax;
                        pLife += nd.IncLife;
                        cur = parent[cur];
                    }
                    double needAtk = Math.Max(0.0, (capNow + 12.0) - (baseAtkBlk + curBlock));
                    double needSp = Math.Max(0.0, capNow - (baseSpBlk + curSpellBlock));
                    double gain = Math.Min(pBlk, needAtk) * 1.15 + Math.Min(pSpBlk, needSp) * 1.10 + pMax * 4.5 + pLife * 35.0;
                    double sc = gain / (d + 0.5);
                    if (sc > bestBlkScore && (pBlk + pSpBlk + pMax) >= 3.0)
                    {
                        bestBlkScore = sc;
                        bestBlkIdx = idx;
                    }
                }
                if (bestBlkIdx < 0) break;
                CommitPathTo(bestBlkIdx);
            }

            // Anchor Versatile Combatant when Attack Block is high (>= 62%) and Spell Block lags (< 56%),
            // converting excess Attack Block 2:1 into Spell Block for genuine 65/65 (87.8/87.8 Lucky on Gladiator)!
            if (baseAtkBlk + curBlock >= 62.0 && baseSpBlk + curSpellBlock < 56.0
                && TryAnchorKeystone("Versatile Combatant", maxTravelPts: 10))
            {
                hasVersatileCombatant = true;
            }
        }
        else if (isMaxResBasin && !hasChaosInoculation)
        {
            int resBudget = Math.Min(phaseAMaxPts - 14, pointsUsed + 20);
            while (pointsUsed < resBudget && curMaxEleRes < 9.0)
            {
                int bestMrIdx = -1;
                double bestMrScore = 0.0;
                int maxSpend = Math.Min(12, resBudget - pointsUsed);
                foreach (int idx in _maxResNotableIndices)
                {
                    if (allocated[idx]) continue;
                    int d = dist[idx];
                    if (d <= 0 || d > maxSpend) continue;
                    double pMr = 0, pShift = 0, pEnd = 0, pLife = 0;
                    int cur = idx;
                    while (cur >= 0 && !allocated[cur])
                    {
                        var nd = _mainNodes[cur];
                        pMr += nd.AvgMaxEleRes;
                        pShift += nd.PhysTakenAsEle;
                        pEnd += nd.EnduranceMax;
                        pLife += nd.IncLife;
                        cur = parent[cur];
                    }
                    double gain = pMr * 6.0 + pShift * 0.8 + pEnd * 3.5 + pLife * 30.0;
                    double sc = gain / (d + 0.5);
                    if (sc > bestMrScore && (pMr + pShift * 0.2 + pEnd) >= 0.8)
                    {
                        bestMrScore = sc;
                        bestMrIdx = idx;
                    }
                }
                if (bestMrIdx < 0) break;
                CommitPathTo(bestMrIdx);
            }
        }

        while (pointsUsed < phaseAMaxPts)
        {
            if (!hasChaosInoculation && curIncLife >= (buildEhp ? TargetTreeIncLife : 0.75) && (!preferEvaSupp || curSupp >= 46.0))
                break;
            if (hasChaosInoculation && curEs >= (buildEhp ? 1.85 : 1.05))
                break;

            double curEhp = EvaluateAnalyticalEhp(
                hasChaosInoculation, curFlatLife, curIncLife, curEs, curInt, curDex,
                curArm, curEva, curSupp, hasGhostDance: preferEvaSupp && !hasChaosInoculation,
                hasIronReflexes: false, hasMoM: false, hasGlancingBlows: false, hasMagebane: false,
                ascPath.AscendancyName, directive.GearTier,
                curBlock, curSpellBlock, curBlockMax, hasVersatileCombatant,
                ctxUsesShield, ctxIsDualWield, ctxUsesStaff,
                curMaxEleRes, curMaxChaosRes, curPhysTakenAs, curEndurMax, curRegenPct);
            double logCurEhp = Math.Log(Math.Max(1.0, curEhp));

            int bestIdx = -1;
            double bestScore = 0.012; // Require meaningful survivability gain per point
            int remaining = phaseAMaxPts - pointsUsed;

            foreach (int idx in phaseACandidates)
            {
                if (allocated[idx]) continue;
                int d = dist[idx];
                if (d <= 0 || d > remaining || d > 16) continue;

                double pIncLife = 0, pFlatLife = 0, pIncEs = 0, pInt = 0, pDex = 0, pArm = 0, pEva = 0, pSupp = 0;
                double pBlk = 0, pSpBlk = 0, pBlkMax = 0, pMaxEle = 0, pMaxChaos = 0, pShift = 0, pEnd = 0, pRegen = 0;
                int cur = idx;
                while (cur >= 0 && !allocated[cur])
                {
                    var nd = _mainNodes[cur];
                    pIncLife += nd.IncLife;
                    pFlatLife += nd.FlatLife;
                    pIncEs += nd.IncEs;
                    pInt += nd.Int;
                    pDex += nd.Dex;
                    pArm += nd.IncArmour;
                    pEva += nd.IncEvasion;
                    pSupp += nd.SpellSuppress;
                    pBlk += nd.GetEffectiveBlock(ctxUsesShield, ctxIsDualWield, ctxUsesStaff);
                    pSpBlk += nd.GetEffectiveSpellBlock(ctxUsesShield, ctxUsesStaff);
                    pBlkMax += nd.BlockChanceMax;
                    pMaxEle += nd.AvgMaxEleRes;
                    pMaxChaos += nd.MaxChaosRes;
                    pShift += nd.PhysTakenAsEle;
                    pEnd += nd.EnduranceMax;
                    pRegen += nd.LifeRegenPct;
                    cur = parent[cur];
                }
                double candEhp = EvaluateAnalyticalEhp(
                    hasChaosInoculation, curFlatLife + pFlatLife, curIncLife + pIncLife,
                    curEs + pIncEs, curInt + pInt, curDex + pDex,
                    curArm + pArm, curEva + pEva, curSupp + pSupp,
                    hasGhostDance: preferEvaSupp && !hasChaosInoculation,
                    hasIronReflexes: false, hasMoM: false, hasGlancingBlows: false, hasMagebane: false,
                    ascPath.AscendancyName, directive.GearTier,
                    curBlock + pBlk, curSpellBlock + pSpBlk, curBlockMax + pBlkMax, hasVersatileCombatant,
                    ctxUsesShield, ctxIsDualWield, ctxUsesStaff,
                    curMaxEleRes + pMaxEle, curMaxChaosRes + pMaxChaos, curPhysTakenAs + pShift,
                    curEndurMax + pEnd, curRegenPct + pRegen);
                double dLogEhp = Math.Log(Math.Max(1.0, candEhp)) - logCurEhp;
                double sc = dLogEhp / (d + 0.5);
                if (sc > bestScore)
                {
                    bestScore = sc;
                    bestIdx = idx;
                }
            }

            if (bestIdx < 0) break;
            CommitPathTo(bestIdx);
        }

        // Phase A2: Grab 1 nearby Mana Reservation Efficiency wheel (Sovereignty / Charisma / Champion of the Cause / Influence)
        // so the character can comfortably run a 50% defensive aura + 50% offensive aura with unreserved mana left!
        if (curResEff < 12.0 && pointsUsed <= MainPassiveBudget - 6)
        {
            int bestResIdx = -1;
            double bestResScore = 0.0;
            int maxResSpend = Math.Min(10, MainPassiveBudget - pointsUsed);
            foreach (int idx in _reservationNotableIndices)
            {
                if (allocated[idx]) continue;
                int d = dist[idx];
                if (d <= 0 || d > maxResSpend) continue;
                double sc = _mainNodes[idx].ManaResEff / (d + 0.5);
                if (sc > bestResScore)
                {
                    bestResScore = sc;
                    bestResIdx = idx;
                }
            }
            if (bestResIdx >= 0)
                CommitPathTo(bestResIdx);
        }

        // Phase A3: Grab 1 nearby Mana Sustain notable (Mana Leech / Mana Regen / Reduced Mana Cost)
        // within 8 points so continuous boss casting/attacking sustains mana cleanly!
        if (pointsUsed <= MainPassiveBudget - 6)
        {
            int bestManaIdx = -1;
            double bestManaScore = 0.0;
            int maxManaSpend = Math.Min(8, MainPassiveBudget - pointsUsed);
            foreach (int idx in _manaSustainNotableIndices)
            {
                if (allocated[idx]) continue;
                int d = dist[idx];
                if (d <= 0 || d > maxManaSpend) continue;
                double sc = _mainNodes[idx].ManaSustain / (d + 0.5);
                if (sc > bestManaScore)
                {
                    bestManaScore = sc;
                    bestManaIdx = idx;
                }
            }
            if (bestManaIdx >= 0)
                CommitPathTo(bestManaIdx);
        }

        // Phase K: Producer-Consumer Keystone Anchoring (Natural Tree Keystones!)
        // Commits compatible offensive & defensive Keystones when pathing cost is cheap so the rest
        // of the tree, auras, flasks, and rare defense bases genuinely build around them.
        bool hasPreciseTechnique = false;
        bool hasIronReflexes = false;
        bool hasGhostDance = false;
        bool hasEldritchBattery = false;
        bool hasDivineShield = false;
        bool hasGlancingBlows = false;
        bool hasMagebane = false;

        if (directive.AnchorKeystones is { Count: > 0 })
        {
            foreach (var ks in directive.AnchorKeystones)
                TryAnchorKeystone(ks, maxTravelPts: 14);
        }

        // Offensive Producer-Consumer Keystones
        bool isBrandSkill = directive.PreferBrandLoop
            || profile.GemTags.Any(t => t.Equals("brand", StringComparison.OrdinalIgnoreCase))
            || profile.SkillName.Contains("Brand", StringComparison.OrdinalIgnoreCase);
        if (isBrandSkill)
            TryAnchorKeystone("Runebinder", maxTravelPts: 12);

        if (directive.PreferTotemProxy)
            TryAnchorKeystone("Ancestral Bond", maxTravelPts: 12);

        if (profile.IsAttack && profile.IsProjectile && !profile.IsDoT)
            TryAnchorKeystone("Point Blank", maxTravelPts: 6);

        if (profile.IsAttack && profile.BaseBleedChance >= 0.15f && profile.BaseSpeed >= 1.5f)
            TryAnchorKeystone("Crimson Dance", maxTravelPts: 8);

        // Precise Technique: Non-crit attack + Accuracy > Max Life -> +40% More Attack Damage!
        // NEVER take Precise Technique ("Never deal Critical Strikes") on Triggered / Crit-trigger skills (e.g. Starfall [Starcaller], Reliquarian: Starcaller)!
        bool requiresCrits = profile.IsTriggered
            || ascPath.Nodes.Any(n => !string.IsNullOrEmpty(n.GrantedTriggerSkillId));
        if (buildAccuracy && profile.IsAttack && !profile.IsDoT && !requiresCrits
            && (curVec.Flags & FeatureFlags.NoCrit) == 0
            && profile.BaseCritChance <= 0.068f
            && curVec.CritMulti < 0.30f
            && ascPath.ClassName is "Ranger" or "Duelist" or "Shadow"
            && TryAnchorKeystone("Precise Technique", maxTravelPts: 8))
        {
            hasPreciseTechnique = true;
            curVec.Flags |= FeatureFlags.NoCrit;
            curVec.LogMoreHitGeneric += MathF.Log(1.40f);
        }

        // Defensive / Sustain Producer-Consumer Keystones (when Build eHP is ON)
        // Mutual-exclusion rules:
        //  - Divine Flesh ("All Damage bypasses Energy Shield") NEVER pairs with ES defense keystones!
        //  - Chaos Inoculation ("Max Life = 1") NEVER pairs with Eldritch Battery, Mind Over Matter, or Divine Flesh!
        bool isDivineFlesh = !hasChaosInoculation && directive.TimelessConqueror.Equals("Xibaqua", StringComparison.OrdinalIgnoreCase);
        bool isBowWeapon = effCtx.WeaponClass.Contains("Bow", StringComparison.OrdinalIgnoreCase);
        bool hasShield = ctxUsesShield && !isBowWeapon;
        if (buildEhp)
        {
            // True Max-Block basin NEVER forces Glancing Blows (keeps full 100% blocked damage negation!).
            // Standard shield basin only takes Glancing Blows when NOT already investing in true block!
            if (hasShield && !isMaxBlockBasin && !hasVersatileCombatant && curBlock < 22.0
                && (directive.PreferShieldBlock || ascPath.ClassName is "Templar" or "Witch" or "Marauder" or "Duelist")
                && TryAnchorKeystone("Glancing Blows", maxTravelPts: 8))
                hasGlancingBlows = true;

            if (!hasChaosInoculation && ascPath.ClassName is "Duelist" or "Marauder" or "Ranger"
                && (directive.ForceDefenseProfile.Equals("Armour", StringComparison.OrdinalIgnoreCase)
                    || (curEva >= curArm * 0.6 && ascPath.ClassName is "Duelist" or "Marauder"))
                && TryAnchorKeystone("Iron Reflexes", maxTravelPts: 7))
            {
                hasIronReflexes = true;
            }

            if (!hasIronReflexes && ascPath.ClassName is "Ranger" or "Shadow" or "Duelist"
                && TryAnchorKeystone("Magebane", maxTravelPts: 7))
            {
                hasMagebane = true;
            }

            if (!isDivineFlesh && !hasIronReflexes && ascPath.ClassName is "Shadow" or "Ranger" or "Witch"
                && TryAnchorKeystone("Ghost Dance", maxTravelPts: 6))
            {
                hasGhostDance = true;
            }

            if (!hasChaosInoculation && !isDivineFlesh && profile.IsSpell && !profile.IsAttack && ascPath.ClassName is "Witch" or "Shadow" or "Templar"
                && TryAnchorKeystone("Eldritch Battery", maxTravelPts: 7))
            {
                hasEldritchBattery = true;
                // Pair Mind Over Matter if right next to our Witch/Templar path (+40% damage split to ES!)
                TryAnchorKeystone("Mind Over Matter", maxTravelPts: 6);
            }

            if (hasChaosInoculation && ascPath.ClassName is "Shadow" or "Witch" or "Templar")
            {
                if (profile.IsAttack) TryAnchorKeystone("Ghost Reaver", maxTravelPts: 8);
                else TryAnchorKeystone("Zealot's Oath", maxTravelPts: 8);
            }

            // Divine Shield caps Energy Shield recovery at Armour -> NEVER take on CI Pure ES builds!
            if (!hasChaosInoculation && !isDivineFlesh && (hasIronReflexes || curArm >= curEva) && ascPath.ClassName is "Templar" or "Marauder" or "Witch"
                && TryAnchorKeystone("Divine Shield", maxTravelPts: 6))
            {
                hasDivineShield = true;
            }

            // Ultra-cheap 1-3 pt DoT defense pickup when our path passes right by Lethe Shade
            TryAnchorKeystone("Lethe Shade", maxTravelPts: 3);
        }

        // Sync flags if explicitly anchored via directive
        if (allocatedKeystones.Contains("Precise Technique", StringComparer.OrdinalIgnoreCase)) hasPreciseTechnique = true;
        if (allocatedKeystones.Contains("Iron Reflexes", StringComparer.OrdinalIgnoreCase)) hasIronReflexes = true;
        if (allocatedKeystones.Contains("Ghost Dance", StringComparer.OrdinalIgnoreCase)) hasGhostDance = true;
        if (allocatedKeystones.Contains("Eldritch Battery", StringComparer.OrdinalIgnoreCase)) hasEldritchBattery = true;
        if (allocatedKeystones.Contains("Divine Shield", StringComparer.OrdinalIgnoreCase)) hasDivineShield = true;
        if (allocatedKeystones.Contains("Glancing Blows", StringComparer.OrdinalIgnoreCase)) hasGlancingBlows = true;
        if (allocatedKeystones.Contains("Magebane", StringComparer.OrdinalIgnoreCase)) hasMagebane = true;

        // Phase B: Attack Accuracy Wheels — strictly capped at 100% Pinnacle Hit Chance
        // (OR Accuracy > EstMaxLife * 1.12 when Precise Technique is anchored — ZERO over-building, ZERO spell side-effects!)
        if (buildAccuracy && profile.IsAttack && ((curVec.Flags & FeatureFlags.NoCrit) == 0 || hasPreciseTechnique))
        {
            int maxWheels = hasPreciseTechnique ? 3 : 2;
            for (int accWheel = 0; accWheel < maxWheels; accWheel++)
            {
                double estHit = EstimatePinnacleHitChancePct(curFlatAcc, curIncAcc, curDex);
                double estAcc = EstimateTotalAccuracy(curFlatAcc, curIncAcc, curDex);
                double estLife = EstimateMaxLife(curFlatLife, curIncLife);
                if (!hasPreciseTechnique && estHit >= 99.5) break;
                if (hasPreciseTechnique && estHit >= 99.5 && estAcc >= estLife * 1.12) break;

                int bestAccIdx = -1;
                double bestAccScore = 0;
                int maxSpend = Math.Min(10, MainPassiveBudget - pointsUsed);
                foreach (int idx in _accuracyNotableIndices)
                {
                    if (allocated[idx]) continue;
                    int d = dist[idx];
                    if (d <= 0 || d > maxSpend) continue;
                    var nd = _mainNodes[idx];
                    double sc = (nd.FlatAcc * 0.015 + nd.IncAcc * 18.0) / (d + 0.5);
                    if (sc > bestAccScore)
                    {
                        bestAccScore = sc;
                        bestAccIdx = idx;
                    }
                }
                if (bestAccIdx < 0) break;
                CommitPathTo(bestAccIdx);
            }
        }

        // Phase S: Non-Greedy Bilinear Stat-Stacking Pivot (Str / Dex / Int / Omni / Mana)
        // Allocates high-density attribute notables when the Factor Graph tests a PerStat scaling unique!
        if (!string.IsNullOrWhiteSpace(directive.ScalingAxis) && pointsUsed < MainPassiveBudget - 15)
        {
            string axis = directive.ScalingAxis;
            int stackBudget = Math.Min(MainPassiveBudget - 18, pointsUsed + 32);
            while (pointsUsed < stackBudget)
            {
                int bestAttrIdx = -1;
                double bestAttrScore = 0.0;
                int maxSpend = Math.Min(12, stackBudget - pointsUsed);
                foreach (int idx in _attributeNotableIndices)
                {
                    if (allocated[idx]) continue;
                    int d = dist[idx];
                    if (d <= 0 || d > maxSpend) continue;

                    double pStat = 0;
                    int cur = idx;
                    while (cur >= 0 && !allocated[cur])
                    {
                        var nd = _mainNodes[cur];
                        pStat += axis switch
                        {
                            "Str" => nd.Str,
                            "Dex" => nd.Dex,
                            "Int" => nd.Int,
                            "Omni" => nd.Str + nd.Dex + nd.Int,
                            "Mana" => nd.Int * 0.7 + nd.ManaSustain * 1.2,
                            _ => 0
                        };
                        cur = parent[cur];
                    }
                    double sc = pStat / (d + 0.4);
                    if (sc > bestAttrScore && pStat >= 25.0)
                    {
                        bestAttrScore = sc;
                        bestAttrIdx = idx;
                    }
                }
                if (bestAttrIdx < 0) break;
                CommitPathTo(bestAttrIdx);
            }
        }

        // Phase T: Timeless Jewel Conqueror Anchoring (when requested by Factor Graph, e.g. Xibaqua -> Divine Flesh!)
        int timelessSocketNodeId = 0;
        int timelessKeystoneNodeId = 0;
        string timelessJewelName = "";
        string timelessJewelRaw = "";
        if (!string.IsNullOrWhiteSpace(directive.TimelessConqueror) && pointsUsed <= MainPassiveBudget - 4)
        {
            var (sockIdx, ksIdx) = FindBestTimelessPair(allocated, dist, parent, MainPassiveBudget - pointsUsed);
            if (sockIdx >= 0 && ksIdx >= 0)
            {
                CommitPathTo(sockIdx);
                CommitPathTo(ksIdx);
                timelessSocketNodeId = _mainNodes[sockIdx].Id;
                timelessKeystoneNodeId = _mainNodes[ksIdx].Id;
                (timelessJewelName, timelessJewelRaw) = BuildTimelessJewelSpec(directive.TimelessConqueror);
                // Replace the conquered keystone label with its real Timeless Conqueror Keystone name
                string conqueredName = _mainNodes[ksIdx].Name;
                allocatedKeystones.RemoveAll(k => k.Equals(conqueredName, StringComparison.OrdinalIgnoreCase));
                allocatedKeystones.Add(GetConquerorKeystoneName(directive.TimelessConqueror));
            }
        }

        // Reserve up to 10 points for 1-point Masteries (Phase M) and 2-point Jewel Sockets (Phase J)
        int offensiveCap = MainPassiveBudget - 10;

        // Phase C: Greedy Prize-Collecting Steiner-Tree Offensive Allocation (marginal d(log DPS) / d(points))
        // Because curVec updates after EVERY wheel, multiplicative synergies (Crit vs DoT/Poison/Impale) self-reinforce!
        while (pointsUsed < offensiveCap)
        {
            int remaining = offensiveCap - pointsUsed;
            var (curDps, _) = MatrixBuildScreener.EvaluateVector(profile, in curVec, ZeroDummyBaseline, 0, 0);
            double logCur = Math.Log(Math.Max(1.0, curDps));

            int bestIdx = -1;
            double bestScore = 0.003; // Require meaningful gain per point

            foreach (int idx in offensiveTargets)
            {
                if (allocated[idx]) continue;
                int d = dist[idx];
                if (d <= 0 || d > remaining || d > 24) continue;

                var targetNode = _mainNodes[idx];
                if (targetNode.Type == "Keystone")
                {
                    // Phase C only greedily allocates Resolute Technique / Elemental Overload;
                    // all mechanic-transforming Keystones are governed by Producer-Consumer Phase K!
                    bool isRt = targetNode.Name.Equals("Resolute Technique", StringComparison.OrdinalIgnoreCase);
                    bool isEo = targetNode.Name.Equals("Elemental Overload", StringComparison.OrdinalIgnoreCase);
                    if (!isRt && !isEo) continue;
                    if (isRt && (hasPreciseTechnique || requiresCrits || curVec.IncCrit > 0.8f || curVec.CritMulti > 0.4f || !profile.IsAttack))
                        continue;
                    if (isEo && (curVec.CritMulti > 0.4f || profile.IsDoT))
                        continue;
                }

                var candVec = curVec;
                double bonusLife = 0;
                double livePullback = 0;
                int cur = idx;
                while (cur >= 0 && !allocated[cur])
                {
                    candVec.AddInPlace(in nodeVec[cur]);
                    bonusLife += _mainNodes[cur].IncLife;
                    if (directive.LiveNodePullbackWeights is { Count: > 0 }
                        && directive.LiveNodePullbackWeights.TryGetValue(_mainNodes[cur].Id, out double lw))
                        livePullback += lw;
                    cur = parent[cur];
                }

                var (newDps, _) = MatrixBuildScreener.EvaluateVector(profile, in candVec, ZeroDummyBaseline, 0, 0);
                double dLog = Math.Log(Math.Max(1.0, newDps)) - logCur;
                double effGain = livePullback > 0
                    ? Math.Max(dLog, dLog * 0.55 + livePullback * 0.70)
                    : dLog;
                if (effGain <= 0) continue;

                double sc = (effGain + bonusLife * 0.25) / d;
                if (sc > bestScore)
                {
                    bestScore = sc;
                    bestIdx = idx;
                }
            }

            if (bestIdx < 0) break;
            CommitPathTo(bestIdx);
        }

        // Phase M: 1-Point Passive Tree Masteries on every allocated wheel!
        // Scores every eligible Mastery effect by d(log DPS + lambda * log EHP) for 1 passive point.
        bool isEleSkill = (profile.BaseFireHit + profile.BaseColdHit + profile.BaseLightHit) > 0
            || gemTagSet.Contains("fire") || gemTagSet.Contains("cold") || gemTagSet.Contains("lightning");
        bool isCritBuildPre = !profile.IsDoT && (curVec.Flags & FeatureFlags.NoCrit) == 0 && !hasPreciseTechnique;

        if (_masteriesByGroupId.Count > 0 && pointsUsed < MainPassiveBudget)
        {
            var (curDpsM, _) = MatrixBuildScreener.EvaluateVector(profile, in curVec, ZeroDummyBaseline, 0, 0);
            double logCurDpsM = Math.Log(Math.Max(1.0, curDpsM));
            var masteryCandidates = new List<(TreeMasteryExport Mastery, TreeMasteryEffectExport Effect, ModFeatureVec ResolvedVec, double Score)>();
            var usedEffects = new HashSet<int>();

            foreach (int gId in allocatedGroupIds)
            {
                if (!_masteriesByGroupId.TryGetValue(gId, out var mastery)) continue;
                TreeMasteryEffectExport? bestFx = null;
                ModFeatureVec bestFxVec = default;
                double bestFxScore = 0.045; // Must beat typical 1-pt notable marginal value!

                foreach (var fx in mastery.Effects)
                {
                    if (usedEffects.Contains(fx.EffectId)) continue;
                    var bv = fx.BaseVec;
                    var fxStats = effCtx.Stats;
                    var rv = (fx.Deltas.Count == 0 && IsZeroVec(in bv))
                        ? default
                        : ModFeatureTable.ResolveTaggedVecForSkill(
                            in bv, fx.Deltas, effCtx.EffectiveModFlags, effCtx.EffectiveKwFlags,
                            skillTypeSet, gemTagSet, skillNameLower, skillBaseNameLower,
                            effCtx.Conditions, in fxStats);

                    var candVec = curVec;
                    candVec.AddInPlace(in rv);
                    var (newDps, _) = MatrixBuildScreener.EvaluateVector(profile, in candVec, ZeroDummyBaseline, 0, 0);
                    double sc = Math.Log(Math.Max(1.0, newDps)) - logCurDpsM;

                    // Special high-value PoB Mastery effects whose conditional mechanics aren't static BaseVecs
                    switch (fx.SpecialTag)
                    {
                        case "InvertEleRes" when isEleSkill && !profile.IsDoT:
                            sc += 0.22; // 25% chance to invert Pinnacle boss 50% ele res -> huge More Ele DPS!
                            break;
                        case "SuppressOnEvaGear" when !hasIronReflexes && buildEhp && curSupp < 52.0:
                            sc += 0.16;
                            break;
                        case "LuckySuppress" when !hasIronReflexes && buildEhp && curSupp is >= 10.0 and < 52.0:
                            sc += 0.13;
                            break;
                        case "EsFromHelm" when hasChaosInoculation || curEs >= 0.40:
                            sc += 0.19;
                            break;
                        case "EsRegen2" when hasChaosInoculation:
                            sc += 0.11;
                            break;
                        case "ResEff12" when curResEff < 30.0:
                            sc += 0.15;
                            break;
                        case "ExtraStrike" when buildClear && profile.IsAttack && profile.IsMelee && gemTagSet.Contains("strike"):
                            sc += 0.20;
                            break;
                        case "InstantLeech" when buildEhp && !profile.IsDoT:
                            sc += 0.09;
                            break;
                        case "PowerCharge" when isCritBuildPre:
                            sc += 0.12;
                            break;
                        case "FrenzyCharge" when profile.IsAttack:
                            sc += 0.10;
                            break;
                        case "LifeNoBodyMod" when !hasChaosInoculation && buildEhp:
                            sc += 0.04;
                            break;
                    }

                    if (hasChaosInoculation)
                        sc += fx.IncEs * 0.45;
                    else
                        sc += fx.IncLife * 0.45 + fx.FlatLife * 0.0018 + (curSupp < 52.0 ? fx.SpellSuppress * 0.010 : 0.0);
                    if (buildEhp && (ctxUsesShield || ctxIsDualWield || ctxUsesStaff))
                        sc += fx.BlockChance * 0.012 + fx.SpellBlockChance * 0.012;
                    if (buildEhp)
                        sc += fx.MaxEleRes * 0.055 + fx.PhysTakenAsEle * 0.010 + fx.LifeRegenPct * 0.025;
                    sc += fx.ManaResEff * 0.010;

                    if (sc > bestFxScore)
                    {
                        bestFxScore = sc;
                        bestFx = fx;
                        bestFxVec = rv;
                    }
                }

                if (bestFx is not null)
                {
                    usedEffects.Add(bestFx.EffectId);
                    masteryCandidates.Add((mastery, bestFx, bestFxVec, bestFxScore));
                }
            }

            foreach (var (m, fx, rv, _) in masteryCandidates.OrderByDescending(x => x.Score).Take(4))
            {
                if (pointsUsed >= MainPassiveBudget) break;
                if (masterySelections.ContainsKey(m.Id)) continue;
                masterySelections[m.Id] = fx.EffectId;
                masteryDescriptions.Add(fx.Description);
                pointsUsed++;
                curVec.AddInPlace(in rv);
                curIncLife += fx.IncLife;
                curFlatLife += fx.FlatLife;
                curEs += fx.IncEs;
                curSupp += fx.SpellSuppress + (fx.SpecialTag == "SuppressOnEvaGear" ? 15.0 : 0.0);
                curResEff += fx.ManaResEff;
            }
        }

        // Phase J: Allocate up to 3 nearby Jewel Sockets (<= 3 pts away; <= 5 pts if immunity constraints need sockets!)
        var activeCon = directive.Constraints is { HasAny: true, ApplyToNextDraft: true } ? directive.Constraints : null;
        bool needJewelImmunity = activeCon is not null && (activeCon.RequireCorruptedBloodImmune
            || activeCon.RequireStunImmune || activeCon.RequireBleedImmune || activeCon.RequirePoisonImmune);
        int jewelCap = Math.Min(3, Math.Max(needJewelImmunity ? 2 : 1, directive.GearTier + 1));
        int maxJewelDist = needJewelImmunity ? 6 : 4;
        int jewelsAllocated = 0;
        while (jewelsAllocated < jewelCap && pointsUsed <= MainPassiveBudget - 2)
        {
            int bestSockIdx = -1;
            int bestSockDist = maxJewelDist;
            foreach (int sIdx in _jewelSocketIndices)
            {
                if (allocated[sIdx]) continue;
                if (_mainNodes[sIdx].Id == timelessSocketNodeId) continue;
                int d = dist[sIdx];
                if (d > 0 && d < bestSockDist && pointsUsed + d <= MainPassiveBudget)
                {
                    bestSockDist = d;
                    bestSockIdx = sIdx;
                }
            }
            if (bestSockIdx < 0) break;
            CommitPathTo(bestSockIdx);
            int sockNodeId = _mainNodes[bestSockIdx].Id;
            bool addCbImplicit = activeCon is { RequireCorruptedBloodImmune: true } && jewelsAllocated == 0;
            bool useAbyssImmunityJewel = activeCon is not null && jewelsAllocated < 2
                && (activeCon.RequireStunImmune || activeCon.RequireBleedImmune || activeCon.RequirePoisonImmune);
            if (useAbyssImmunityJewel)
            {
                socketedJewels[sockNodeId] = BuildConstraintAbyssJewel(
                    profile, hasChaosInoculation,
                    addCbImplicit,
                    needStun: activeCon!.RequireStunImmune,
                    needBleed: activeCon.RequireBleedImmune,
                    needPoison: activeCon.RequirePoisonImmune);
            }
            else
            {
                socketedJewels[sockNodeId] = BuildGradientMatchedRareJewel(profile, hasChaosInoculation, isCritBuildPre, directive.ScalingAxis, directive.GearTier, addCbImplicit);
            }
            if (hasChaosInoculation) curEs += 0.08; else curIncLife += 0.07;
            if (isCritBuildPre) curVec.CritMulti += 0.24f;
            else if (profile.IsDoT) curVec.IncDot += 0.16f;
            else curVec.IncGeneric += 0.16f;
            curVec.IncSpeed += 0.06f;
            jewelsAllocated++;
        }

        // Phase D: Spend any remaining points on nearest high-value Defensive / ES / Suppression / Offensive Notables
        while (pointsUsed < MainPassiveBudget)
        {
            int remaining = MainPassiveBudget - pointsUsed;
            int bestDefIdx = -1;
            double bestDefScore = 0.0;
            foreach (int idx in _notableAndKeystoneIndices)
            {
                if (allocated[idx]) continue;
                var nd = _mainNodes[idx];
                if (nd.Type != "Notable") continue;
                int d = dist[idx];
                if (d <= 0 || d > remaining || d > 16) continue;
                double defVal = hasChaosInoculation
                    ? (nd.IncEs * 120.0 + nd.Int * 0.45 + (curSupp < 52.0 ? nd.SpellSuppress * 1.1 : 0.0))
                    : (nd.IncLife * 100.0 + nd.FlatLife * 0.12 + nd.IncArmour * 20.0 + nd.IncEvasion * 20.0 + (curSupp < 52.0 ? nd.SpellSuppress * 1.2 : 0.0));
                if (defVal <= 1.0) continue;
                double sc = defVal / (d + 0.5);
                if (sc > bestDefScore)
                {
                    bestDefScore = sc;
                    bestDefIdx = idx;
                }
            }
            if (bestDefIdx >= 0)
            {
                CommitPathTo(bestDefIdx);
                continue;
            }

            var (curDps, _) = MatrixBuildScreener.EvaluateVector(profile, in curVec, ZeroDummyBaseline, 0, 0);
            double logCur = Math.Log(Math.Max(1.0, curDps));
            int bestAdj = -1;
            double bestAdjScore = 0.0;

            for (int i = 0; i < nCount; i++)
            {
                if (allocated[i] || dist[i] != 1) continue;
                var nd = _mainNodes[i];
                if (nd.Type is "Keystone" or "Socket") continue;

                var candVec = curVec;
                candVec.AddInPlace(in nodeVec[i]);
                var (newDps, _) = MatrixBuildScreener.EvaluateVector(profile, in candVec, ZeroDummyBaseline, 0, 0);
                double defAdj = hasChaosInoculation
                    ? (nd.IncEs * 0.8 + nd.Int * 0.005)
                    : (nd.IncLife * 0.6 + nd.IncArmour * 0.15 + nd.IncEvasion * 0.15 + (curSupp < 52.0 ? nd.SpellSuppress * 0.02 : 0.0));
                double sc = (Math.Log(Math.Max(1.0, newDps)) - logCur) + defAdj;
                if (sc > bestAdjScore)
                {
                    bestAdjScore = sc;
                    bestAdj = i;
                }
            }

            if (bestAdj < 0) break;
            CommitPathTo(bestAdj);
        }

        // Determine coherent Rare Gear Defense Profile matching our allocated Keystones & gradient stats
        string defProfile;
        if (hasChaosInoculation)
            defProfile = "CI_ES";
        else if (!string.IsNullOrWhiteSpace(directive.ForceDefenseProfile)
            && directive.ForceDefenseProfile is not ("MaxBlock" or "Block" or "MaxRes"))
            defProfile = directive.ForceDefenseProfile;
        else if (isMaxBlockBasin)
            defProfile = (curEs >= 0.15 || hasDivineShield) ? "ArmourES" : "Armour";
        else if (isMaxResBasin)
            defProfile = "Armour";
        else if (hasIronReflexes)
            defProfile = hasDivineShield ? "ArmourES" : "Armour";
        else if (hasGhostDance || ascPath.AscendancyName.Equals("Trickster", StringComparison.OrdinalIgnoreCase) || (curSupp >= 18.0 && curEs >= 0.15))
            defProfile = "EvasionES";
        else if (hasEldritchBattery || hasDivineShield)
            defProfile = (curEva > curArm * 1.15) ? "EvasionES" : "ArmourES";
        else if (curEva + curDex * 0.002 > curArm + curStr * 0.002 || hasMagebane || curSupp >= 18.0)
            defProfile = "Evasion";
        else
            defProfile = "Armour";

        // Phase E: Multi-Hop Defensive Auras + Offensive/Clear Auras/Heralds under Reservation Cap
        // Keep ~18% mana headroom (unless Eldritch Battery) so skills pay mana costs cleanly without Stage-2a/2d repair evals!
        // At GearTier >= 2, factor realistic Helmet Eldritch Mana Reservation Efficiency (+8..9%) + Enlighten Lv3 (0.92x — NEVER Lv4!).
        double maxResCap = hasEldritchBattery ? 92.0 : 82.0;
        double eldritchHelmResEff = directive.GearTier >= 3 ? 9.0 : (directive.GearTier == 2 ? 8.0 : 0.0);
        int auraEnlightenLvl = directive.GearTier >= 2 ? EndgameScalingCatalog.MaxAllowedEnlightenLevel : 0;
        double enlightenMult = auraEnlightenLvl == 3 ? 0.92 : 1.0;
        double CalcReservedPct(double rawPct) => Math.Ceiling(rawPct * enlightenMult * 100.0 / Math.Max(100.0, 100.0 + curResEff + eldritchHelmResEff));
        double resUsed = 0.0;
        var chosenAuras = new List<string>();
        var usedAuraIdx = new HashSet<int>();

        bool TryAddAura(string auraName, double overridePct = 0.0)
        {
            int idx = _auras.FindIndex(a => a.Name.Equals(auraName, StringComparison.OrdinalIgnoreCase));
            if (idx < 0 || usedAuraIdx.Contains(idx)) return false;
            double cost = overridePct > 0 ? overridePct : CalcReservedPct(_auras[idx].ReservationPct);
            if (resUsed + cost > maxResCap) return false;
            usedAuraIdx.Add(idx);
            chosenAuras.Add(_auras[idx].Name);
            resUsed += cost;
            curVec.AddInPlace(in auraVecs[idx]);
            return true;
        }

        // Constraint-Driven Elemental Ailment Immunity (Lagrangian dual):
        // Purity of Elements grants authentic 100% Freeze/Shock/Ignite/Chill immunity + 34% All Ele Res inside PoB!
        if (activeCon is { HasAnyEleAilmentConstraint: true })
        {
            TryAddAura("Purity of Elements");
        }

        if (buildEhp)
        {
            if (hasChaosInoculation)
            {
                TryAddAura("Discipline");
                if (hasShield)
                    TryAddAura("Tempest Shield");
                if (resUsed + CalcReservedPct(50.0) <= maxResCap)
                    TryAddAura(ascPath.AscendancyName.Equals("Trickster", StringComparison.OrdinalIgnoreCase) ? "Grace" : "Determination");
            }
            else
            {
                string primaryDefAura = (hasIronReflexes || defProfile.StartsWith("Evasion", StringComparison.OrdinalIgnoreCase))
                    ? "Grace"
                    : "Determination";
                TryAddAura(primaryDefAura);

                if (hasShield)
                    TryAddAura("Tempest Shield");
            }
        }

        double estHitPreAura = profile.IsAttack ? EstimatePinnacleHitChancePct(curFlatAcc, curIncAcc, curDex) : 100.0;
        bool needsPrecision = profile.IsAttack && buildAccuracy
            && (hasPreciseTechnique || ((curVec.Flags & FeatureFlags.NoCrit) == 0 && estHitPreAura < 99.5));

        if (needsPrecision)
            TryAddAura("Precision", overridePct: hasPreciseTechnique ? 8.0 : 4.0);

        for (int pick = 0; pick < 3; pick++)
        {
            var (curDps, _) = MatrixBuildScreener.EvaluateVector(profile, in curVec, ZeroDummyBaseline, 0, 0);
            int bestA = -1;
            double bestGain = 1.03;

            for (int i = 0; i < _auras.Count; i++)
            {
                if (usedAuraIdx.Contains(i) || _auras[i].IsDefensive) continue;
                bool isPrecision = _auras[i].Name.Equals("Precision", StringComparison.OrdinalIgnoreCase);
                if (isPrecision && !needsPrecision && (profile.IsDoT || (curVec.Flags & FeatureFlags.NoCrit) != 0 || hasPreciseTechnique)) continue;
                double costPct = isPrecision ? 4.0 : CalcReservedPct(_auras[i].ReservationPct);
                if (resUsed + costPct > maxResCap) continue;

                if (profile.IsDoT && (_auras[i].Name.Equals("Anger", StringComparison.OrdinalIgnoreCase)
                    || _auras[i].Name.Equals("Wrath", StringComparison.OrdinalIgnoreCase)))
                    continue;

                var candVec = curVec;
                candVec.AddInPlace(in auraVecs[i]);
                var (newDps, _) = MatrixBuildScreener.EvaluateVector(profile, in candVec, ZeroDummyBaseline, 0, 0);
                double mult = newDps / Math.Max(1.0, curDps);
                if (profile.IsDoT && _auras[i].Name.Equals("Malevolence", StringComparison.OrdinalIgnoreCase))
                    mult = Math.Max(mult, 1.24);
                if (buildClear && !profile.IsDoT
                    && (_auras[i].Name.Equals("Herald of Ice", StringComparison.OrdinalIgnoreCase)
                     || _auras[i].Name.Equals("Herald of Ash", StringComparison.OrdinalIgnoreCase)))
                    mult *= 1.09;

                if (mult > bestGain)
                {
                    bestGain = mult;
                    bestA = i;
                }
            }

            if (bestA < 0) break;
            usedAuraIdx.Add(bestA);
            chosenAuras.Add(_auras[bestA].Name);
            double chosenPct = _auras[bestA].Name.Equals("Precision", StringComparison.OrdinalIgnoreCase) ? 4.0 : CalcReservedPct(_auras[bestA].ReservationPct);
            resUsed += chosenPct;
            curVec.AddInPlace(in auraVecs[bestA]);
        }

        // Secondary 25% Defensive Layer (Flesh and Stone / Arctic Armour) when reservation permits
        if (buildEhp && resUsed + CalcReservedPct(25.0) <= maxResCap)
        {
            bool isStationaryChannel = profile.GemTags.Any(t => t.Equals("channelling", StringComparison.OrdinalIgnoreCase));
            if (isStationaryChannel)
                TryAddAura("Arctic Armour");
            else
                TryAddAura("Flesh and Stone");
        }

        if (profile.IsSpell && !profile.IsAttack && !hasEldritchBattery && resUsed <= 72.0)
        {
            chosenAuras.Add("Clarity");
            resUsed += 8.0;
        }

        // Flat-reservation Vitality for low-regen Life builds ONLY when generous spare mana exists (never crowds Precision!)
        if (buildEhp && !hasChaosInoculation && curRegenPct < 1.5 && resUsed <= 68.0)
        {
            TryAddAura("Vitality", overridePct: 6.0);
        }

        // Disable Enlighten Lv3 if we ended up with < 2 auras (no point paying for Enlighten on 1 aura!)
        if (chosenAuras.Count < 2)
            auraEnlightenLvl = 0;

        // Phase F: Honest, Attainable Endgame Scaling Layers (Skill-Matched Eldritch Implicits + Realistic Watcher's Eye!)
        bool isCritBuild = !profile.IsDoT && (curVec.Flags & FeatureFlags.NoCrit) == 0 && !hasPreciseTechnique;
        bool isHighTier = directive.GearTier >= 2;

        var eldritch = EndgameScalingCatalog.SelectEldritchImplicits(
            profile, chosenAuras, defProfile, directive.ScalingAxis, directive.GearTier, buildClear, buildEhp,
            algebraicCategory: AlgebraicCategory);

        string watchersEyeLabel = "";
        double watchersEyePrice = 0.0;
        if (isHighTier && socketedJewels.Count > 0)
        {
            var eye = EndgameScalingCatalog.BuildRealisticWatchersEye(
                profile, chosenAuras, hasChaosInoculation, isCritBuild, directive.GearTier,
                algebraicCategory: AlgebraicCategory);
            if (eye is not null)
            {
                int firstSock = socketedJewels.Keys.OrderBy(k => k).First();
                socketedJewels[firstSock] = eye.Value.RawText;
                watchersEyeLabel = eye.Value.DisplayName;
                watchersEyePrice = eye.Value.EstimatedChaos;
            }
        }

        // Honest Flask Selection: NEVER pad Pinnacle Boss DPS with 1-use Bottled Faith / Dying Sun unless backed by
        // a real flask-sustain engine (Pathfinder or The Traitor)! Use honest sustained flasks otherwise.
        bool hasBossFlaskEngine = EndgameScalingCatalog.HasPassiveFlaskChargeEngine(
            ascPath.AscendancyName, directive.TimelessConqueror, AlgebraicCategory);
        var activeFlasks = new List<string>(5);
        if (hasChaosInoculation)
        {
            // CI uses ZERO Life flasks -> 5 utility flasks!
            activeFlasks.Add("Jade");
            activeFlasks.Add("Granite");
            activeFlasks.Add("Silver");
            activeFlasks.Add(isCritBuild
                ? (isHighTier && hasBossFlaskEngine ? "BottledFaith" : "Diamond")
                : "Quartz");
            activeFlasks.Add(profile.IsAttack && isEleSkill && isHighTier
                ? "PrismaticTincture"
                : (profile.IsProjectile && isHighTier && hasBossFlaskEngine ? "DyingSun" : (isHighTier ? "TasteOfHate" : "Diamond")));
        }
        else if (hasIronReflexes)
        {
            activeFlasks.Add("Granite");
            activeFlasks.Add("Jade");
            activeFlasks.Add("Amethyst");
            activeFlasks.Add(profile.IsAttack && isEleSkill && isHighTier ? "PrismaticTincture"
                : (isCritBuild && isHighTier && hasBossFlaskEngine ? "BottledFaith" : (isCritBuild ? "Diamond" : "Silver")));
        }
        else if (defProfile.StartsWith("Evasion", StringComparison.OrdinalIgnoreCase))
        {
            activeFlasks.Add("Jade");
            activeFlasks.Add("Quartz");
            activeFlasks.Add("Amethyst");
            activeFlasks.Add(profile.IsAttack && isEleSkill && isHighTier ? "PrismaticTincture"
                : (isCritBuild && isHighTier && hasBossFlaskEngine ? "BottledFaith" : (isCritBuild ? "Diamond" : "Silver")));
        }
        else
        {
            activeFlasks.Add("Granite");
            activeFlasks.Add("Basalt");
            activeFlasks.Add("Amethyst");
            activeFlasks.Add(isCritBuild && isHighTier && hasBossFlaskEngine ? "BottledFaith"
                : (profile.IsAttack && isEleSkill && isHighTier ? "PrismaticTincture" : (isCritBuild ? "Diamond" : "Silver")));
        }

        var (_, _, flaskUptimeNote) = EndgameScalingCatalog.EvaluateHonestFlaskUptime(
            ascPath.AscendancyName, directive.TimelessConqueror, activeFlasks, isBossConfig: true, algebraicCategory: AlgebraicCategory, hasFlaskEngineOverride: hasBossFlaskEngine);

        // Producer-Gated Honest Combat Buff Flags (ONLY enabled when backed by an actual equipped producer!)
        var genBuffs = ComputeProducerGatedBuffs(profile, ascPath.AscendancyName, activeFlasks, chosenAuras, eldritch.UnlockedBuffFlags, directive, isEleSkill, hasBossFlaskEngine);

        // Select high-value Amulet Anoint (strictly a notable NOT already allocated on the passive tree!)
        string anoint = ChooseSmartAmuletAnoint(profile, directive, allocatedNotableSet, buildClear, buildEhp, isCritBuild, resUsed, hasChaosInoculation);

        var (finalDps, _) = MatrixBuildScreener.EvaluateVector(profile, in curVec, ZeroDummyBaseline, 0, 0);
        double finalAnalyticalEhp = EvaluateAnalyticalEhp(
            hasChaosInoculation, curFlatLife, curIncLife, curEs, curInt, curDex,
            curArm, curEva, curSupp, hasGhostDance, hasIronReflexes,
            allocatedKeystones.Contains("Mind Over Matter", StringComparer.OrdinalIgnoreCase),
            hasGlancingBlows, hasMagebane, ascPath.AscendancyName, directive.GearTier,
            curBlock, curSpellBlock, curBlockMax,
            hasVersatileCombatant || allocatedKeystones.Contains("Versatile Combatant", StringComparer.OrdinalIgnoreCase),
            ctxUsesShield, ctxIsDualWield, ctxUsesStaff,
            curMaxEleRes, curMaxChaosRes, curPhysTakenAs, curEndurMax, curRegenPct);

        // Combine main-tree node IDs + Mastery node IDs + 8 Ascendancy node IDs into one clean PoB hashList
        var allNodeIds = new List<int>(allocList.Count + masterySelections.Count + ascPath.NodeIds.Length);
        foreach (int idx in allocList) allNodeIds.Add(_mainNodes[idx].Id);
        foreach (int mid in masterySelections.Keys) allNodeIds.Add(mid);
        allNodeIds.AddRange(ascPath.NodeIds);

        // Note: buildAccuracy only affects Attack builds, so TreeHash is invariant to buildAccuracy on Spells!
        string masteryHash = string.Join(",", masterySelections.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}:{kv.Value}"));
        string jewelHash = string.Join(",", socketedJewels.Keys.OrderBy(x => x)) + (string.IsNullOrEmpty(watchersEyeLabel) ? "" : "|" + watchersEyeLabel);
        string eldHash = string.Join(";", eldritch.ImplicitsBySlot.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + string.Join("|", kv.Value)));
        string cHash = activeCon is not null ? activeCon.Signature : "";
        string rawHash = $"{ascPath.ClassId}|{ascPath.AscendClassId}|{(profile.IsAttack && buildAccuracy ? 1 : 0)}{(buildClear ? 1 : 0)}{(buildEhp ? 1 : 0)}|{defProfile}|{directive.ScalingAxis}|{directive.GearTier}|{anoint}|{timelessSocketNodeId}:{directive.TimelessConqueror}|C={cHash}|M={masteryHash}|J={jewelHash}|E={eldHash}|ENL={auraEnlightenLvl}|{string.Join(",", allNodeIds.OrderBy(x => x))}|{string.Join(",", chosenAuras)}|{string.Join(",", activeFlasks)}|{string.Join(",", genBuffs)}";
        string shortHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawHash)))[..12];

        var spec = new SolvedTreeSpec
        {
            ClassId = ascPath.ClassId,
            ClassName = ascPath.ClassName,
            AscendClassId = ascPath.AscendClassId,
            AscendancyName = ascPath.AscendancyName,
            NodeIds = allNodeIds,
            MasterySelections = masterySelections,
            MasteryDescriptions = masteryDescriptions,
            MainPointsUsed = pointsUsed,
            AuraGemNames = chosenAuras,
            HighlightNotables = pickedNotables.Distinct().Take(10).ToList(),
            AllocatedKeystones = allocatedKeystones.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            DefenseProfile = defProfile,
            ScalingAxis = directive.ScalingAxis,
            AnointNotable = anoint,
            TimelessSocketNodeId = timelessSocketNodeId,
            TimelessKeystoneNodeId = timelessKeystoneNodeId,
            TimelessJewelName = timelessJewelName,
            TimelessJewelRaw = timelessJewelRaw,
            SocketedJewels = socketedJewels,
            EldritchImplicitsBySlot = eldritch.ImplicitsBySlot,
            EldritchSummary = eldritch.Summary,
            WatchersEyeLabel = watchersEyeLabel,
            WatchersEyeChaosPrice = watchersEyePrice,
            AuraEnlightenLevel = auraEnlightenLvl,
            FlaskUptimeNote = flaskUptimeNote,
            ActiveFlasks = activeFlasks,
            GeneratedBuffFlags = genBuffs,
            TreeHash = shortHash
        };

        return new SolvedTreeResult(spec, curVec, finalDps, curIncLife, finalAnalyticalEhp);
    }

    private static string BuildGradientMatchedRareJewel(
        SkillBaseProfile profile,
        bool isCI,
        bool isCrit,
        string scalingAxis,
        int gearTier,
        bool corruptedBloodImmune = false)
    {
        string defLine = isCI ? "8% increased maximum Energy Shield\n" : "7% increased maximum Life\n";
        string baseJewel = isCI ? "Cobalt Jewel" : (profile.IsAttack ? "Viridian Jewel" : "Crimson Jewel");
        string impBlock = corruptedBloodImmune ? "Implicits: 1\nCorrupted Blood cannot be inflicted on you\n" : "";
        string off1, off2;
        if (profile.IsDoT)
        {
            off1 = "+8% to Damage over Time Multiplier\n";
            off2 = "12% increased Damage over Time\n";
        }
        else if (isCrit)
        {
            off1 = "+15% to Global Critical Strike Multiplier\n";
            off2 = profile.IsSpell
                ? "+15% to Critical Strike Multiplier for Spell Damage\n"
                : "+15% to Critical Strike Multiplier with Elemental Skills\n";
        }
        else
        {
            off1 = profile.IsAttack ? "6% increased Attack Speed\n" : "5% increased Cast Speed\n";
            off2 = "14% increased Damage\n";
        }
        string statLine = scalingAxis switch
        {
            "Str" => "+14 to Strength\n",
            "Dex" => "+14 to Dexterity\n",
            "Int" => "+14 to Intelligence\n",
            "Omni" => "+10 to all Attributes\n",
            _ => (isCI ? "+14 to Intelligence\n" : (gearTier >= 2 ? "+10% to all Elemental Resistances\n" : ""))
        };
        return $"Rarity: RARE\nDrafted Rare Jewel\n{baseJewel}\n{impBlock}{defLine}{off1}{off2}{statLine}";
    }

    private static string BuildConstraintAbyssJewel(
        SkillBaseProfile profile,
        bool isCI,
        bool corruptedBloodImmune,
        bool needStun,
        bool needBleed,
        bool needPoison)
    {
        string baseJewel = profile.IsSpell ? "Hypnotic Eye Jewel" : "Searching Eye Jewel";
        string impBlock = corruptedBloodImmune ? "Implicits: 1\nCorrupted Blood cannot be inflicted on you\n" : "";
        string defLine = isCI ? "+34 to maximum Energy Shield\n" : "+34 to maximum Life\n";
        var mods = new List<string> { defLine };
        if (needStun) mods.Add("50% chance to Avoid being Stunned\n");
        if (needBleed) mods.Add("50% chance to Avoid Bleeding\n");
        if (needPoison) mods.Add("50% chance to Avoid being Poisoned\n");
        if (mods.Count < 4)
            mods.Add(profile.IsAttack ? "6% increased Attack Speed if you've dealt a Critical Strike Recently\n" : "5% increased Cast Speed if you've dealt a Critical Strike Recently\n");
        return $"Rarity: RARE\nConstraint Abyss Jewel\n{baseJewel}\n{impBlock}{string.Concat(mods.Take(4))}";
    }

    private static List<string> ComputeProducerGatedBuffs(
        SkillBaseProfile profile,
        string ascName,
        List<string> activeFlasks,
        List<string> chosenAuras,
        HashSet<string> eldritchUnlockedBuffs,
        TreeSolveDirective directive,
        bool isEleSkill,
        bool hasBossFlaskEngine)
    {
        var buffs = new HashSet<string>(StringComparer.Ordinal);
        // Ascendancy-produced buffs (strictly verified continuous producers!)
        if (ascName.Equals("Inquisitor", StringComparison.OrdinalIgnoreCase)
            || chosenAuras.Any(a => a.Equals("Zealotry", StringComparison.OrdinalIgnoreCase)))
            buffs.Add("ConsecratedGround");
        if (ascName.Equals("Deadeye", StringComparison.OrdinalIgnoreCase))
            buffs.Add("Tailwind");
        if (ascName is "Assassin" or "Occultist" or "Hierophant")
            buffs.Add("PowerCharges");
        if (ascName is "Trickster" or "Slayer" or "Gladiator" or "Warden")
            buffs.Add("FrenzyCharges");
        if (ascName is "Juggernaut" or "Slayer" or "Chieftain" or "Hierophant")
            buffs.Add("EnduranceCharges");
        if (ascName.Equals("Occultist", StringComparison.OrdinalIgnoreCase) && profile.BaseChaosHit > 0)
            buffs.Add("Withered");
        if (ascName.Equals("Champion", StringComparison.OrdinalIgnoreCase))
            buffs.Add("Intimidated");

        // Subspace / Flask-produced buffs (strictly honest uptime: BottledFaith Consecrated Ground ONLY with boss flask sustain!)
        if (directive.ScalingAxis.Equals("PowerCharge", StringComparison.OrdinalIgnoreCase))
        {
            buffs.Add("PowerCharges");
            buffs.Add("FrenzyCharges");
        }
        if (hasBossFlaskEngine && activeFlasks.Contains("BottledFaith"))
            buffs.Add("ConsecratedGround");
        if (activeFlasks.Contains("Silver"))
            buffs.Add("Onslaught");

        // Slot-gated Eldritch Implicit buffs (e.g. "Intimidated:Gloves", "Unnerved:Gloves", "EnduranceCharges:Body Armour"):
        // pob_bridge.lua verifies the rare item is ACTUALLY equipped in that slot (not replaced by a Unique!) before enabling!
        foreach (var eb in eldritchUnlockedBuffs)
            buffs.Add(eb);

        if (profile.BaseColdHit > 0 || profile.GemTags.Any(t => t.Equals("cold", StringComparison.OrdinalIgnoreCase))
            || profile.WeaponBaseCategory.StartsWith("Ele", StringComparison.OrdinalIgnoreCase))
            buffs.Add("Chilled");
        if (profile.BaseLightHit > 0 || profile.GemTags.Any(t => t.Equals("lightning", StringComparison.OrdinalIgnoreCase))
            || profile.WeaponBaseCategory.StartsWith("Ele", StringComparison.OrdinalIgnoreCase))
            buffs.Add("Shocked");
        if (profile.BaseFireHit > 0 || profile.GemTags.Any(t => t.Equals("fire", StringComparison.OrdinalIgnoreCase))
            || profile.WeaponBaseCategory.StartsWith("Ele", StringComparison.OrdinalIgnoreCase))
            buffs.Add("Ignited");
        if (profile.WeaponBaseCategory.StartsWith("Ele", StringComparison.OrdinalIgnoreCase)
            || ((profile.BaseColdHit > 0 ? 1 : 0) + (profile.BaseFireHit > 0 ? 1 : 0) + (profile.BaseLightHit > 0 ? 1 : 0)) >= 2)
            buffs.Add("Trinity");

        // Honest Leeching gate: ONLY enable when the build actually has a verified leech source (Attack/Slayer/Shadow/Trickster),
        // NOT blindly on zero-leech spell builds! (Eldritch Gloves leech is slot-gated via "Leeching:Gloves" above.)
        if (!profile.IsDoT && (profile.IsAttack || ascName is "Slayer" or "Trickster" or "Shadow"))
            buffs.Add("Leeching");

        return buffs.OrderBy(x => x, StringComparer.Ordinal).ToList();
    }

    private (int SocketIdx, int KeystoneIdx) FindBestTimelessPair(bool[] allocated, int[] dist, int[] parent, int remainingBudget)
    {
        int bestSock = -1, bestKs = -1;
        int bestCost = Math.Min(12, remainingBudget);
        var pathUnion = new HashSet<int>(24);
        foreach (var (sockIdx, ksIndices) in _socketsWithKeystones)
        {
            int dSock = allocated[sockIdx] ? 0 : dist[sockIdx];
            if (dSock == int.MaxValue || dSock > bestCost) continue;
            foreach (int ksIdx in ksIndices)
            {
                // Do not overwrite a Keystone the build already intentionally allocated!
                if (allocated[ksIdx]) continue;
                int dKs = dist[ksIdx];
                if (dKs == int.MaxValue || dKs > bestCost) continue;
                // Compute exact union cost of both paths (discounts shared travel prefix!)
                pathUnion.Clear();
                for (int c = sockIdx; c >= 0 && !allocated[c]; c = parent[c]) pathUnion.Add(c);
                for (int c = ksIdx; c >= 0 && !allocated[c]; c = parent[c]) pathUnion.Add(c);
                int total = pathUnion.Count;
                if (total <= bestCost)
                {
                    bestCost = total;
                    bestSock = sockIdx;
                    bestKs = ksIdx;
                }
            }
        }
        return (bestSock, bestKs);
    }

    public static string GetConquerorKeystoneName(string conqueror) => conqueror.Trim().ToLowerInvariant() switch
    {
        "xibaqua" => "Divine Flesh",
        "doryani" => "Corrupted Soul",
        "dominus" => "Inner Conviction",
        "balbala" => "The Traitor",
        "rakiata" => "Tempered by War",
        _ => conqueror
    };

    public static (string DisplayName, string RawItemText) BuildTimelessJewelSpec(string conqueror) => conqueror.Trim().ToLowerInvariant() switch
    {
        "xibaqua" => ("Glorious Vanity (Xibaqua → Divine Flesh)",
            "Rarity: UNIQUE\nGlorious Vanity\nTimeless Jewel\nLimited to: 1 Historic\nRadius: Large\nImplicits: 0\nBathed in the blood of 4215 sacrificed in the name of Xibaqua\nPassives in radius are Conquered by the Vaal\nHistoric\n"),
        "doryani" => ("Glorious Vanity (Doryani → Corrupted Soul)",
            "Rarity: UNIQUE\nGlorious Vanity\nTimeless Jewel\nLimited to: 1 Historic\nRadius: Large\nImplicits: 0\nBathed in the blood of 4215 sacrificed in the name of Doryani\nPassives in radius are Conquered by the Vaal\nHistoric\n"),
        "dominus" => ("Militant Faith (Dominus → Inner Conviction)",
            "Rarity: UNIQUE\nMilitant Faith\nTimeless Jewel\nLimited to: 1 Historic\nRadius: Large\nImplicits: 0\nCarved to glorify 4120 new faithful converted by High Templar Dominus\nPassives in radius are Conquered by the Templars\nHistoric\n"),
        "balbala" => ("Brutal Restraint (Balbala → The Traitor)",
            "Rarity: UNIQUE\nBrutal Restraint\nTimeless Jewel\nLimited to: 1 Historic\nRadius: Large\nImplicits: 0\nDenoted service of 2150 dekhara in the akhara of Balbala\nPassives in radius are Conquered by the Maraketh\nHistoric\n"),
        "rakiata" => ("Lethal Pride (Rakiata → Tempered by War)",
            "Rarity: UNIQUE\nLethal Pride\nTimeless Jewel\nLimited to: 1 Historic\nRadius: Large\nImplicits: 0\nCommanded leadership over 14210 warriors under Rakiata\nPassives in radius are Conquered by the Karui\nHistoric\n"),
        _ => ("", "")
    };

    private static string ChooseSmartAmuletAnoint(
        SkillBaseProfile profile,
        TreeSolveDirective directive,
        HashSet<string> allocatedNotables,
        bool buildClear,
        bool buildEhp,
        bool isCritBuild,
        double resUsed,
        bool isCI = false)
    {
        string[] candidates;
        if (isCI)
            candidates = ["Arcane Focus", "Unnatural Calm", "Charisma", "Utmost Intellect"];
        else if (directive.ScalingAxis.Equals("Str", StringComparison.OrdinalIgnoreCase))
            candidates = ["Beef", "Utmost Might", "Constitution"];
        else if (directive.ScalingAxis.Equals("Dex", StringComparison.OrdinalIgnoreCase))
            candidates = ["Utmost Swiftness", "Agility", "Charisma"];
        else if (directive.ScalingAxis.Equals("Int", StringComparison.OrdinalIgnoreCase))
            candidates = ["Utmost Intellect", "Wisdom of the Glade", "Charisma"];
        else if (directive.ScalingAxis.Equals("Omni", StringComparison.OrdinalIgnoreCase))
            candidates = ["Utmost Intellect", "Utmost Might", "Utmost Swiftness"];
        else if (directive.ScalingAxis.Equals("PowerCharge", StringComparison.OrdinalIgnoreCase))
            candidates = ["Infused", "Overcharge", "Assassination"];
        else if (buildClear && profile.IsAttack && profile.IsMelee && profile.GemTags.Any(t => t.Equals("strike", StringComparison.OrdinalIgnoreCase)))
            candidates = ["Tribal Fury", "Charisma", "Constitution"];
        else if (directive.PreferTotemProxy)
            candidates = ["Panopticon", "Watchtowers", "Charisma"];
        else if (resUsed >= 78.0)
            candidates = ["Charisma", "Sovereignty", "Champion of the Cause", "Constitution"];
        else if (profile.IsDoT)
            candidates = ["Acrimony", "Corruption", "Growth and Decay", "Constitution"];
        else if (isCritBuild)
            candidates = ["Assassination", "Heartseeker", "Throatseeker", "Constitution"];
        else if (buildEhp)
            candidates = ["Constitution", "Golem's Blood", "Sanctity", "Charisma"];
        else
            candidates = ["Divine Judgement", "Constitution", "Charisma"];

        foreach (var cand in candidates)
        {
            if (!allocatedNotables.Contains(cand))
                return cand;
        }
        return "";
    }

    private static bool IsZeroVec(in ModFeatureVec v) => v.IsZeroOffense();

    public sealed record TreePerturbationCandidate(
        string Title,
        string Detail,
        int RegretCost,
        List<int> NewNodeIds,
        Dictionary<int, int> NewMasteries,
        List<string> RefundedNames,
        List<string> AllocatedNames);

    /// <summary>
    /// Ranks the top unallocated Amulet Anoint Notables for a skill using PoB's exact passive node ModLists (0 Regrets!).
    /// </summary>
    public List<(string NotableName, double Score)> RankTopAnointCandidates(
        SkillBaseProfile profile,
        IReadOnlyCollection<int> currentAllocatedNodeIds,
        string currentAnoint,
        int count = 8)
    {
        var ctx = PrepareSkillContext(profile);
        var allocatedSet = new HashSet<int>(currentAllocatedNodeIds);
        var midRef = new ModFeatureVec
        {
            IncGeneric = 2.40f,
            IncSpeed = 0.35f,
            IncCrit = profile.IsDoT ? 0f : 1.50f,
            CritMulti = profile.IsDoT ? 0f : 1.00f
        };
        var (baseDps, _) = MatrixBuildScreener.EvaluateVector(profile, in midRef, ZeroDummyBaseline, 0, 0);

        var scored = new List<(string Name, double Gain)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(currentAnoint))
            seen.Add(currentAnoint.Trim());

        foreach (int idx in _notableAndKeystoneIndices)
        {
            var n = _mainNodes[idx];
            if (n.Type != "Notable" || string.IsNullOrWhiteSpace(n.Name)) continue;
            if (allocatedSet.Contains(n.Id)) continue;
            if (!seen.Add(n.Name)) continue;

            var nv = ctx.NodeVec[idx];
            double gain = 0;
            if (!nv.IsZeroOffense())
            {
                var comb = midRef;
                comb.AddInPlace(in nv);
                var (newDps, _) = MatrixBuildScreener.EvaluateVector(profile, in comb, ZeroDummyBaseline, 0, 0);
                gain = (newDps - baseDps) / Math.Max(1.0, baseDps);
            }
            // Small defensive/reservation tie-breaker so Charisma / Constitution / Arcane Focus also surface when helpful
            gain += n.ManaResEff * 0.25 + n.IncLife * 0.12 + n.IncEs * 0.12 + n.SpellSuppress * 0.002;
            if (gain > 0.01)
                scored.Add((n.Name, gain));
        }

        return scored
            .OrderByDescending(x => x.Gain)
            .Take(Math.Max(1, count))
            .ToList();
    }

    /// <summary>
    /// Enumerates 1-Regret Mastery effect swaps on already-allocated Mastery nodes of a character's passive tree.
    /// </summary>
    public List<(int MasteryNodeId, int NewEffectId, string OldDesc, string NewDesc, double Gain)> EnumerateMasterySwaps(
        IReadOnlyDictionary<int, int> currentMasteries,
        SkillBaseProfile profile,
        int maxCandidates = 6)
    {
        var results = new List<(int, int, string, string, double)>();
        if (currentMasteries.Count == 0) return results;

        var ctx = PrepareSkillContext(profile);
        var midRef = new ModFeatureVec
        {
            IncGeneric = 2.40f,
            IncSpeed = 0.35f,
            IncCrit = profile.IsDoT ? 0f : 1.50f,
            CritMulti = profile.IsDoT ? 0f : 1.00f
        };
        var (baseDps, _) = MatrixBuildScreener.EvaluateVector(profile, in midRef, ZeroDummyBaseline, 0, 0);

        double ScoreEffect(TreeMasteryEffectExport fx)
        {
            var bv = fx.BaseVec;
            var ev = ModFeatureTable.ResolveTaggedVecForSkill(
                in bv, fx.Deltas, profile.SkillModFlags, profile.SkillKeywordFlags,
                ctx.SkillTypeSet, ctx.GemTagSet, ctx.SkillNameLower, ctx.SkillBaseNameLower);
            double off = 0;
            if (!ev.IsZeroOffense())
            {
                var comb = midRef;
                comb.AddInPlace(in ev);
                var (d, _) = MatrixBuildScreener.EvaluateVector(profile, in comb, ZeroDummyBaseline, 0, 0);
                off = (d - baseDps) / Math.Max(1.0, baseDps);
            }
            return off + fx.IncLife * 0.25 + fx.IncEs * 0.25 + fx.ManaResEff * 0.40 + fx.SpellSuppress * 0.004;
        }

        foreach (var (mNodeId, curEffId) in currentMasteries)
        {
            if (!_masteriesByNodeId.TryGetValue(mNodeId, out var mastery)) continue;
            var curFx = mastery.Effects.FirstOrDefault(e => e.EffectId == curEffId);
            double curScore = curFx is not null ? ScoreEffect(curFx) : 0.0;
            string curDesc = curFx?.Description ?? "Current Mastery";

            var bestAlt = mastery.Effects
                .Where(e => e.EffectId != curEffId)
                .Select(e => (Fx: e, Score: ScoreEffect(e)))
                .OrderByDescending(x => x.Score)
                .FirstOrDefault();

            if (bestAlt.Fx is not null && bestAlt.Score > curScore + 0.015)
            {
                results.Add((mNodeId, bestAlt.Fx.EffectId, curDesc, bestAlt.Fx.Description, bestAlt.Score - curScore));
            }
        }

        return results
            .OrderByDescending(x => x.Item5)
            .Take(Math.Max(1, maxCandidates))
            .ToList();
    }

    /// <summary>
    /// Regret-Budgeted Passive Tree Perturbation Solver:
    ///   1. Scores every removable non-locked node in the character's REAL allocated tree.
    ///   2. Iteratively prunes up to k &lt;= regretBudget lowest-value non-articulation nodes (strictly preserving
    ///      graph connectivity from Class Start, all Ascendancy/Cluster nodes, Jewel Sockets, and locked Keystones).
    ///   3. Re-allocates those exact k freed points onto the highest-marginal-gain reachable Notables/Keystones via
    ///      anchored multi-source BFS Steiner regrafting.
    /// </summary>
    public List<TreePerturbationCandidate> PerturbTreeWithinRegretBudget(
        SkillBaseProfile profile,
        int classId,
        int ascendClassId,
        IReadOnlyList<int> currentNodeIds,
        IReadOnlyDictionary<int, int> currentMasteries,
        IReadOnlyCollection<string> lockedKeystones,
        int regretBudget,
        bool preferEhp = false)
    {
        var candidates = new List<TreePerturbationCandidate>();
        if (regretBudget <= 0 || currentNodeIds.Count < 10) return candidates;
        if (!_classStartIdxByClassId.TryGetValue(classId, out int startIdx)) return candidates;

        var ctx = PrepareSkillContext(profile);
        var lockedKsSet = new HashSet<string>(lockedKeystones, StringComparer.OrdinalIgnoreCase);

        // Split current allocated IDs into main-tree indices vs preserved non-main IDs (Ascendancy, Masteries, Clusters)
        var baseAllocMain = new HashSet<int>();
        var preservedOtherIds = new List<int>();
        foreach (int nid in currentNodeIds)
        {
            if (_idToMainIdx.TryGetValue(nid, out int mIdx))
            {
                if (_mainNodes[mIdx].Type == "Mastery")
                    preservedOtherIds.Add(nid);
                else
                    baseAllocMain.Add(mIdx);
            }
            else
            {
                preservedOtherIds.Add(nid);
            }
        }
        baseAllocMain.Add(startIdx);
        if (baseAllocMain.Count < 8) return candidates;

        // Protect class start, all currently socketed jewel sockets, and explicitly locked Keystones!
        var protectedIdx = new HashSet<int> { startIdx };
        foreach (int idx in baseAllocMain)
        {
            var n = _mainNodes[idx];
            if (n.Type == "Socket") protectedIdx.Add(idx);
            if (n.Type == "Keystone" && lockedKsSet.Contains(n.Name)) protectedIdx.Add(idx);
        }

        // Compute current tree's aggregate vector as realistic baseline for exact marginal node scoring
        var treeBaseVec = new ModFeatureVec
        {
            IncGeneric = 1.0f,
            IncSpeed = 0.15f,
            IncCrit = profile.IsDoT ? 0f : 0.80f,
            CritMulti = profile.IsDoT ? 0f : 0.50f
        };
        foreach (int idx in baseAllocMain)
            treeBaseVec.AddInPlace(in ctx.NodeVec[idx]);
        var (baseDps, _) = MatrixBuildScreener.EvaluateVector(profile, in treeBaseVec, ZeroDummyBaseline, 0, 0);

        // Score every main-tree node (both currently allocated and candidate targets)
        var nodeScore = new double[_mainNodes.Length];
        for (int i = 0; i < _mainNodes.Length; i++)
        {
            var n = _mainNodes[i];
            double off = 0;
            if (!ctx.NodeVec[i].IsZeroOffense())
            {
                var comb = treeBaseVec;
                comb.AddInPlace(in ctx.NodeVec[i]);
                var (d, _) = MatrixBuildScreener.EvaluateVector(profile, in comb, ZeroDummyBaseline, 0, 0);
                off = (d - baseDps) / Math.Max(1.0, baseDps) * 100.0;
            }
            double def = (n.IncLife * 14.0 + n.IncEs * 12.0 + n.SpellSuppress * 0.22 + n.IncArmour * 3.5 + n.IncEvasion * 3.5 + n.ManaResEff * 18.0)
                * (preferEhp ? 1.8 : 0.75);
            nodeScore[i] = off + def;
        }

        bool IsStillConnected(HashSet<int> set, int skipIdx)
        {
            int targetCount = set.Count - (set.Contains(skipIdx) ? 1 : 0);
            if (targetCount <= 1) return true;
            var visited = new HashSet<int> { startIdx };
            var q = new Queue<int>();
            q.Enqueue(startIdx);
            while (q.Count > 0)
            {
                int u = q.Dequeue();
                foreach (int v in _adj[u])
                {
                    if (v != skipIdx && set.Contains(v) && visited.Add(v))
                        q.Enqueue(v);
                }
            }
            return visited.Count == targetCount;
        }

        // Test 2-3 regret budget tiers (e.g. 4, 8, min(16, regretBudget))
        var tiers = new List<int>();
        if (regretBudget >= 4) tiers.Add(4);
        if (regretBudget >= 8) tiers.Add(8);
        if (regretBudget >= 14) tiers.Add(Math.Min(16, regretBudget));
        if (tiers.Count == 0) tiers.Add(regretBudget);

        var seenTreeSigs = new HashSet<string>();

        foreach (int kMax in tiers)
        {
            var curSet = new HashSet<int>(baseAllocMain);
            var refunded = new List<int>();

            // Phase 1: Greedily prune up to kMax weakest non-articulation, non-protected leaf/branch nodes
            for (int step = 0; step < kMax; step++)
            {
                int bestDrop = -1;
                double lowestVal = double.MaxValue;

                foreach (int idx in curSet)
                {
                    if (protectedIdx.Contains(idx)) continue;
                    // Prefer leaf nodes (degree <= 1 inside curSet) first, or low-degree non-articulation nodes
                    int degInTree = 0;
                    foreach (int nb in _adj[idx])
                        if (curSet.Contains(nb)) degInTree++;
                    if (degInTree > 2) continue;

                    double sc = nodeScore[idx] + (degInTree == 1 ? 0.0 : 0.35);
                    if (sc < lowestVal && IsStillConnected(curSet, idx))
                    {
                        lowestVal = sc;
                        bestDrop = idx;
                    }
                }

                if (bestDrop < 0) break;
                curSet.Remove(bestDrop);
                refunded.Add(bestDrop);
            }

            if (refunded.Count == 0) continue;

            // Phase 2: Re-spend refunded.Count freed points via anchored multi-source BFS Steiner regrafting!
            int pointsLeft = refunded.Count;
            var refundedSet = new HashSet<int>(refunded);
            var added = new List<int>();

            while (pointsLeft > 0)
            {
                // Multi-source BFS from curSet to find shortest paths to all unallocated nodes within pointsLeft
                var dist = new int[_mainNodes.Length];
                var parent = new int[_mainNodes.Length];
                Array.Fill(dist, -1);
                var q = new Queue<int>();
                foreach (int a in curSet)
                {
                    dist[a] = 0;
                    parent[a] = -1;
                    q.Enqueue(a);
                }

                while (q.Count > 0)
                {
                    int u = q.Dequeue();
                    if (dist[u] >= pointsLeft) continue;
                    foreach (int v in _adj[u])
                    {
                        if (dist[v] != -1) continue;
                        if (_mainNodes[v].Type == "Mastery") continue;
                        if (_mainNodes[v].Type == "Keystone" && !SafeKeystones.Contains(_mainNodes[v].Name)) continue;
                        dist[v] = dist[u] + 1;
                        parent[v] = u;
                        q.Enqueue(v);
                    }
                }

                // Pick highest (pathTotalScore / pathLen) target not in original refunded set (to ensure net progress!)
                int bestTarget = -1;
                double bestRatio = 0.0;

                for (int i = 0; i < _mainNodes.Length; i++)
                {
                    int d = dist[i];
                    if (d <= 0 || d > pointsLeft) continue;
                    if (refundedSet.Contains(i)) continue;
                    if (d > 1 && _mainNodes[i].Type != "Notable" && _mainNodes[i].Type != "Keystone") continue;

                    double pathVal = 0;
                    int trace = i;
                    while (trace >= 0 && dist[trace] > 0)
                    {
                        pathVal += nodeScore[trace];
                        trace = parent[trace];
                    }
                    double ratio = pathVal / d;
                    if (ratio > bestRatio)
                    {
                        bestRatio = ratio;
                        bestTarget = i;
                    }
                }

                if (bestTarget < 0) break;

                // Allocate full shortest path from curSet to bestTarget
                var pathNodes = new List<int>();
                int cur = bestTarget;
                while (cur >= 0 && dist[cur] > 0)
                {
                    pathNodes.Add(cur);
                    cur = parent[cur];
                }
                foreach (int pn in pathNodes)
                {
                    if (curSet.Add(pn))
                    {
                        added.Add(pn);
                        pointsLeft--;
                    }
                }
            }

            // Re-add any leftover unspent points back from refunded (highest-value first) so total points stay exact!
            if (pointsLeft > 0)
            {
                foreach (int rf in refunded.OrderByDescending(i => nodeScore[i]))
                {
                    if (pointsLeft <= 0) break;
                    if (_adj[rf].Any(nb => curSet.Contains(nb)) && curSet.Add(rf))
                        pointsLeft--;
                }
            }

            var netRefunded = baseAllocMain.Except(curSet).ToList();
            var netAdded = curSet.Except(baseAllocMain).ToList();
            if (netRefunded.Count == 0 || netAdded.Count == 0) continue;

            // Only emit if analytical net score genuinely improves!
            double netDelta = netAdded.Sum(i => nodeScore[i]) - netRefunded.Sum(i => nodeScore[i]);
            if (netDelta <= 0.4) continue;

            var finalNodeIds = new List<int>(curSet.Count + preservedOtherIds.Count);
            foreach (int idx in curSet) finalNodeIds.Add(_mainNodes[idx].Id);
            finalNodeIds.AddRange(preservedOtherIds);
            finalNodeIds.Sort();

            string sig = string.Join(",", finalNodeIds);
            if (!seenTreeSigs.Add(sig)) continue;

            var refundedNames = netRefunded
                .Select(i => _mainNodes[i])
                .OrderByDescending(n => n.Type == "Notable" ? 2 : n.Type == "Keystone" ? 3 : 1)
                .Select(n => n.Name)
                .Distinct()
                .Take(4)
                .ToList();
            var addedNames = netAdded
                .Select(i => _mainNodes[i])
                .OrderByDescending(n => n.Type == "Notable" ? 2 : n.Type == "Keystone" ? 3 : 1)
                .Select(n => n.Name)
                .Distinct()
                .Take(4)
                .ToList();

            string focusLabel = preferEhp ? "eHP" : "DPS";
            string title = $"Respec {netRefunded.Count} pts ({focusLabel}) → {string.Join(", ", addedNames.Take(2))}";
            string detail = $"Refund {netRefunded.Count} pts ({string.Join(", ", refundedNames)}) → Allocate {netAdded.Count} pts ({string.Join(", ", addedNames)})";

            candidates.Add(new TreePerturbationCandidate(
                Title: title,
                Detail: detail,
                RegretCost: netRefunded.Count,
                NewNodeIds: finalNodeIds,
                NewMasteries: new Dictionary<int, int>(currentMasteries),
                RefundedNames: refundedNames,
                AllocatedNames: addedNames));
        }

        return candidates;
    }
}
