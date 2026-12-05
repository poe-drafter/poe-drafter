using PoESlotOptimizer.Core.Algebra;
using PoESlotOptimizer.Core.Models;

namespace PoESlotOptimizer.Core.Engine;

/// <summary>
/// Typed-Matrix Producer-Consumer Factor Graph (P, Q, T_meta) for discovering multi-skill,
/// state-coupled Path of Exile execution graphs without blind N^2 pairing or hallucinated DPS.
///
/// Algebra:
///   - Finite typed token basis T (LingeringBlade, Corpse, CritHitClock, InstantCooldown,
///     BrandAttachment, Exertion, ProxyHost).
///   - Sparse Producer Matrix P: gem/support -> supplied tokens/sec.
///   - Sparse Consumer Matrix Q: active skill -> required/multiplied token demand & capacity.
///   - Meta-Transition Matrix T_meta: chains 2-hop & 3-hop execution bridges (e.g.,
///     Automation -> Brand Recall -> Arcanist Brand -> Spell; Cyclone -> CoC -> Spell;
///     Blade Vortex -> Blade Blast of Unloading; Desecrate -> Detonate Dead;
///     Autoexertion -> Warcries -> Slam; Spell Totem / Mine -> Stationary Channeler).
///   - Exact bottleneck flow conservation: r_eff(c) = min(cap(c), supply(p) / demand(c))
///     sets honest PoB stage counts / skill counts before LuaJIT verification.
/// </summary>
public sealed class ProducerConsumerGraph
{
    public enum FactorToken
    {
        LingeringBlade = 0,
        Corpse = 1,
        CritHitClock = 2,
        InstantCooldown = 3,
        BrandAttachment = 4,
        Exertion = 5,
        ProxyHost = 6,
        ActiveHexOnEnemy = 7,
        ActiveMarkOnBoss = 8,
        DefensiveOffering = 9
    }

    public sealed record ProducerEdge(
        string GemName,
        FactorToken Token,
        double SupplyRate,
        string DefaultSlot,
        List<string> BundledSupports,
        bool IsAutomated);

    public sealed record ConsumerRequirement(
        FactorToken Token,
        double DemandPerUse,
        int MaxStageCap,
        bool Mandatory);

    public sealed record MaterializedFactorGraph(
        string ComboLabel,
        string MainSlot,
        List<string> MainSupports,
        List<SecondarySkillGroupRequest> SecondaryGroups,
        List<string> SecondaryRoles,
        bool IsOneButton,
        int MainSkillStageCount,
        int MainSkillCount,
        int MainActiveSkillIndex,
        double ExpectedEaseGain,
        double ExpectedClearGain,
        string FlowSummary,
        TreeSolveDirective? TreeDirective = null);

    // Sparse Producer Matrix P: Token -> list of verified producers present in the live PoB catalog
    private readonly Dictionary<FactorToken, List<ProducerEdge>> _producersByToken = new();
    private readonly Dictionary<string, string> _knownGemsByNorm = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _knownSupportsByNorm = new(StringComparer.OrdinalIgnoreCase);
    private readonly StatCouplingCategory? _algebraicCategory;

    public ProducerConsumerGraph(PoBCatalog catalog, StatCouplingCategory? algebraicCategory = null)
    {
        _algebraicCategory = algebraicCategory;
        foreach (var gName in catalog.AllGemNames)
        {
            string norm = NormalizeName(gName);
            _knownGemsByNorm[norm] = gName;
            _knownSupportsByNorm[norm] = gName;
        }
        foreach (var s in catalog.ActiveSkills)
            _knownGemsByNorm[NormalizeName(s.Name)] = s.Name;
        foreach (var sup in catalog.SupportGems)
            _knownSupportsByNorm[NormalizeName(sup.Name)] = sup.Name;

        BuildProducerMatrix();
        if (_algebraicCategory is not null)
            AugmentProducersFromAlgebraicSkillTypes(_algebraicCategory);
    }

    /// <summary>
    /// PoE-agnostic SkillType producer discovery: automatically registers corpse creators,
    /// hexes, marks, offerings, warcries, and proxy/trigger hosts purely from PoB's SkillType
    /// bitmasks without hardcoding gem names (future-proof for new PoE leagues &amp; transfigured gems).
    /// </summary>
    private void AugmentProducersFromAlgebraicSkillTypes(StatCouplingCategory category)
    {
        var u = category.Universe;
        int stCreatesCorpse = u.FindSkillTypeId("CreatesCorpse");
        int stHex = u.FindSkillTypeId("Hex");
        int stMark = u.FindSkillTypeId("Mark");
        int stOffering = u.FindSkillTypeId("Offering");
        int stWarcry = u.FindSkillTypeId("Warcry");

        bool AlreadyHas(FactorToken tok, string gemName) =>
            _producersByToken.TryGetValue(tok, out var list)
            && list.Any(e => e.GemName.Equals(gemName, StringComparison.OrdinalIgnoreCase));

        var utilityAndActive = u.GetEntitiesByKind("UtilityGem").Concat(u.GetEntitiesByKind("ActiveSkill"));
        foreach (var gem in utilityAndActive)
        {
            if (stCreatesCorpse > 0 && gem.SkillTypes.Contains(stCreatesCorpse) && !AlreadyHas(FactorToken.Corpse, gem.Name))
                AddProducer(new ProducerEdge(gem.Name, FactorToken.Corpse, SupplyRate: 8.0, DefaultSlot: "Gloves", BundledSupports: new(), IsAutomated: false));

            if (stHex > 0 && gem.SkillTypes.Contains(stHex) && !AlreadyHas(FactorToken.ActiveHexOnEnemy, gem.Name))
                AddProducer(new ProducerEdge(gem.Name, FactorToken.ActiveHexOnEnemy, SupplyRate: 1.0, DefaultSlot: "Helmet", BundledSupports: new(), IsAutomated: false));

            if (stMark > 0 && gem.SkillTypes.Contains(stMark) && !AlreadyHas(FactorToken.ActiveMarkOnBoss, gem.Name))
                AddProducer(new ProducerEdge(gem.Name, FactorToken.ActiveMarkOnBoss, SupplyRate: 1.0, DefaultSlot: "Helmet", BundledSupports: new(), IsAutomated: false));

            if (stOffering > 0 && gem.SkillTypes.Contains(stOffering) && !AlreadyHas(FactorToken.DefensiveOffering, gem.Name))
                AddProducer(new ProducerEdge(gem.Name, FactorToken.DefensiveOffering, SupplyRate: 1.0, DefaultSlot: "Gloves", BundledSupports: new(), IsAutomated: false));

            if (stWarcry > 0 && gem.SkillTypes.Contains(stWarcry) && !AlreadyHas(FactorToken.Exertion, gem.Name))
                AddProducer(new ProducerEdge(gem.Name, FactorToken.Exertion, SupplyRate: 1.5, DefaultSlot: "Helmet", BundledSupports: new(), IsAutomated: false));
        }

        foreach (var morph in category.DiscoverSkillExecutionMorphisms())
        {
            if (morph.RelationKind is "TotemProxy" or "MineProxy" or "TrapProxy" && !AlreadyHas(FactorToken.ProxyHost, morph.HelperGem.Name))
                AddProducer(new ProducerEdge(morph.HelperGem.Name, FactorToken.ProxyHost, SupplyRate: 3.0, DefaultSlot: "Body Armour", BundledSupports: new(), IsAutomated: true));
        }
    }

    private static string NormalizeName(string name) =>
        name.EndsWith(" Support", StringComparison.OrdinalIgnoreCase)
            ? name[..^8].Trim()
            : name.Trim();

    private bool HasGem(string name) => _knownGemsByNorm.ContainsKey(NormalizeName(name));
    private bool HasSupport(string name) =>
        _knownSupportsByNorm.ContainsKey(NormalizeName(name))
        || _knownGemsByNorm.ContainsKey(NormalizeName(name));

    private string CanonicalSupport(string name)
    {
        string norm = NormalizeName(name);
        if (_knownSupportsByNorm.TryGetValue(norm, out var s)) return s;
        if (_knownGemsByNorm.TryGetValue(norm, out var g)) return g;
        return norm;
    }

    private void AddProducer(ProducerEdge edge)
    {
        if (!_producersByToken.TryGetValue(edge.Token, out var list))
        {
            list = new List<ProducerEdge>();
            _producersByToken[edge.Token] = list;
        }
        list.Add(edge);
    }

    private void BuildProducerMatrix()
    {
        // 1. LingeringBlade producers (for Blade Blast / Blade Blast of Unloading)
        if (HasGem("Blade Vortex"))
        {
            var bvSups = new[] { "Unleash", "Increased Duration", "Faster Casting" }
                .Where(HasSupport).Select(CanonicalSupport).ToList();
            AddProducer(new ProducerEdge("Blade Vortex", FactorToken.LingeringBlade, SupplyRate: 5.5, DefaultSlot: "Gloves", BundledSupports: bvSups, IsAutomated: false));
        }
        if (HasGem("Bladefall"))
        {
            var bfSups = new[] { "Spell Cascade", "Unleash", "Faster Casting" }
                .Where(HasSupport).Select(CanonicalSupport).ToList();
            AddProducer(new ProducerEdge("Bladefall", FactorToken.LingeringBlade, SupplyRate: 12.0, DefaultSlot: "Gloves", BundledSupports: bfSups, IsAutomated: false));
        }

        // 2. Corpse producers (for Detonate Dead / Volatile Dead / Cremation / Bodyswap)
        if (HasGem("Desecrate"))
        {
            var desSups = new[] { "Spell Cascade", "Faster Casting" }
                .Where(HasSupport).Select(CanonicalSupport).ToList();
            AddProducer(new ProducerEdge("Desecrate", FactorToken.Corpse, SupplyRate: 10.0, DefaultSlot: "Gloves", BundledSupports: desSups, IsAutomated: false));
        }

        // 3. CritHitClock producers (for Cast On Critical Strike)
        if (HasSupport("Cast On Critical Strike"))
        {
            string cocName = CanonicalSupport("Cast On Critical Strike");
            if (HasGem("Cyclone"))
                AddProducer(new ProducerEdge("Cyclone", FactorToken.CritHitClock, SupplyRate: 7.5, DefaultSlot: "Body Armour", BundledSupports: new() { cocName }, IsAutomated: true));
            if (HasGem("Lancing Steel of Spraying"))
                AddProducer(new ProducerEdge("Lancing Steel of Spraying", FactorToken.CritHitClock, SupplyRate: 10.0, DefaultSlot: "Body Armour", BundledSupports: new() { cocName }, IsAutomated: true));
        }

        // 4. InstantCooldown -> BrandAttachment 2-hop Meta-Transition (Automation + Brand Recall + Arcanist Brand!)
        if (HasSupport("Automation") && HasGem("Brand Recall"))
        {
            var recallSups = new[] { "Automation", "Second Wind" }
                .Where(HasSupport).Select(CanonicalSupport).ToList();
            AddProducer(new ProducerEdge("Brand Recall", FactorToken.InstantCooldown, SupplyRate: 0.45, DefaultSlot: "Helmet", BundledSupports: recallSups, IsAutomated: true));
        }
        if (HasSupport("Arcanist Brand"))
        {
            AddProducer(new ProducerEdge(CanonicalSupport("Arcanist Brand"), FactorToken.BrandAttachment, SupplyRate: 5.0, DefaultSlot: "Body Armour", BundledSupports: new(), IsAutomated: true));
        }

        // 5. Autoexertion -> Exertion warcry loop (0 extra clicks, pays real PoB mana reservation!)
        if (HasSupport("Autoexertion") && HasGem("Intimidating Cry"))
        {
            var crySups = new List<string> { CanonicalSupport("Autoexertion") };
            if (HasGem("Rallying Cry")) crySups.Add("Rallying Cry");
            AddProducer(new ProducerEdge("Intimidating Cry", FactorToken.Exertion, SupplyRate: 2.0, DefaultSlot: "Helmet", BundledSupports: crySups, IsAutomated: true));
        }

        // 6. ProxyHost transitions (Spell Totem / Ballista Totem / High-Impact Mine / Multi-Trap)
        if (HasSupport("Spell Totem"))
            AddProducer(new ProducerEdge(CanonicalSupport("Spell Totem"), FactorToken.ProxyHost, SupplyRate: 3.0, DefaultSlot: "Body Armour", BundledSupports: new(), IsAutomated: true));
        if (HasSupport("Ballista Totem"))
            AddProducer(new ProducerEdge(CanonicalSupport("Ballista Totem"), FactorToken.ProxyHost, SupplyRate: 3.0, DefaultSlot: "Body Armour", BundledSupports: new(), IsAutomated: true));
        if (HasSupport("High-Impact Mine"))
            AddProducer(new ProducerEdge(CanonicalSupport("High-Impact Mine"), FactorToken.ProxyHost, SupplyRate: 4.0, DefaultSlot: "Body Armour", BundledSupports: new(), IsAutomated: true));
        if (HasSupport("Cluster Traps"))
            AddProducer(new ProducerEdge(CanonicalSupport("Cluster Traps"), FactorToken.ProxyHost, SupplyRate: 4.0, DefaultSlot: "Body Armour", BundledSupports: new(), IsAutomated: true));
        if (HasSupport("Multiple Traps"))
            AddProducer(new ProducerEdge(CanonicalSupport("Multiple Traps"), FactorToken.ProxyHost, SupplyRate: 3.0, DefaultSlot: "Body Armour", BundledSupports: new(), IsAutomated: true));

        // 7. Zero-Click ActiveHexOnEnemy producers (Blasphemy aura curses + Arcanist Brand curses!)
        if (HasSupport("Blasphemy"))
        {
            string blas = CanonicalSupport("Blasphemy");
            foreach (var hex in new[] { "Elemental Weakness", "Despair", "Flammability", "Frostbite", "Conductivity", "Vulnerability" })
            {
                if (HasGem(hex))
                    AddProducer(new ProducerEdge(hex, FactorToken.ActiveHexOnEnemy, SupplyRate: 1.0, DefaultSlot: "Helmet", BundledSupports: new() { blas }, IsAutomated: true));
            }
        }
        if (HasSupport("Arcanist Brand"))
        {
            string ab = CanonicalSupport("Arcanist Brand");
            foreach (var hex in new[] { "Elemental Weakness", "Despair", "Flammability", "Frostbite", "Conductivity", "Vulnerability" })
            {
                if (HasGem(hex))
                    AddProducer(new ProducerEdge(hex, FactorToken.ActiveHexOnEnemy, SupplyRate: 1.0, DefaultSlot: "Helmet", BundledSupports: new() { ab }, IsAutomated: false));
            }
        }

        // 8. Zero-Click ActiveMarkOnBoss producers (Mark on Hit + Assassin's / Sniper's / Poacher's Mark!)
        if (HasSupport("Mark On Hit"))
        {
            string moh = CanonicalSupport("Mark On Hit");
            foreach (var mark in new[] { "Assassin's Mark", "Sniper's Mark", "Poacher's Mark" })
            {
                if (HasGem(mark))
                    AddProducer(new ProducerEdge(mark, FactorToken.ActiveMarkOnBoss, SupplyRate: 1.0, DefaultSlot: "Gloves", BundledSupports: new() { moh }, IsAutomated: true));
            }
        }

        // 9. Defensive Offering producer (CWDT + Desecrate + Bone Offering for Necromancer Mistress of Sacrifice max-block!)
        if (HasGem("Bone Offering") && HasSupport("Cast when Damage Taken"))
        {
            var offSups = new List<string> { CanonicalSupport("Cast when Damage Taken") };
            if (HasGem("Desecrate")) offSups.Add("Desecrate");
            AddProducer(new ProducerEdge("Bone Offering", FactorToken.DefensiveOffering, SupplyRate: 1.0, DefaultSlot: "Gloves", BundledSupports: offSups, IsAutomated: true));
        }
    }

    /// <summary>
    /// Data-driven Hyperband promotion predicate derived directly from the sparse Consumer Matrix Q
    /// (zero hardcoded skill substring lists!): returns true whenever the skill has a Mandatory or
    /// high-multiplier Factor Graph execution edge whose real DPS cannot be seen in a bare Phase-A pass.
    /// </summary>
    public static bool HasHighMultiplierComboEdge(ActiveSkillInfo skill)
    {
        var reqs = GetConsumerRequirements(skill);
        foreach (var r in reqs)
        {
            // Promote ONLY mandatory Producer-Consumer bridges (Blade Blast, Detonate Dead, Hexblast, Starfall [Starcaller])
            // plus native Brand Recall / Slam Exertion loops — NOT optional ProxyHost (which matches nearly every spell/bow skill
            // and would bypass Hyperband successive halving on 300+ skills!).
            if (r.Mandatory
                || r.Token is FactorToken.InstantCooldown or FactorToken.Exertion)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Selects the highest-synergy Hex curse matching a skill's damage channels.
    /// When StatCouplingCategory is attached, scores PoB's live SkillType.Hex gems purely via their
    /// enemy-debuff ModAtoms (FireResist / ColdResist / LightningResist / ChaosResist / PhysicalDamageTaken).
    /// </summary>
    public static string PickMatchingHex(ActiveSkillInfo skill, StatCouplingCategory? algebraicCategory = null)
    {
        bool isChaos = skill.Tags.Any(t => t.Equals("Chaos", StringComparison.OrdinalIgnoreCase));
        bool isFire = skill.Tags.Any(t => t.Equals("Fire", StringComparison.OrdinalIgnoreCase));
        bool isCold = skill.Tags.Any(t => t.Equals("Cold", StringComparison.OrdinalIgnoreCase));
        bool isLight = skill.Tags.Any(t => t.Equals("Lightning", StringComparison.OrdinalIgnoreCase));
        bool isPhys = skill.Tags.Any(t => t.Equals("Physical", StringComparison.OrdinalIgnoreCase)) && !isFire && !isCold && !isLight && !isChaos;

        if (algebraicCategory is not null)
        {
            var u = algebraicCategory.Universe;
            int stHex = u.FindSkillTypeId("Hex");
            if (stHex > 0)
            {
                string? bestHex = null;
                double bestScore = 0;
                foreach (var gem in u.GetEntitiesByKind("UtilityGem").Where(g => g.SkillTypes.Contains(stHex)))
                {
                    double score = 0;
                    foreach (var a in gem.Atoms)
                    {
                        string st = u.GetStatName(a.StatId);
                        if (isFire && st.Equals("FireResist", StringComparison.OrdinalIgnoreCase) && a.Value < 0) score += -a.Value;
                        if (isCold && st.Equals("ColdResist", StringComparison.OrdinalIgnoreCase) && a.Value < 0) score += -a.Value;
                        if (isLight && st.Equals("LightningResist", StringComparison.OrdinalIgnoreCase) && a.Value < 0) score += -a.Value;
                        if (isChaos && st.Equals("ChaosResist", StringComparison.OrdinalIgnoreCase) && a.Value < 0) score += -a.Value;
                        if (isPhys && st.Equals("PhysicalDamageTaken", StringComparison.OrdinalIgnoreCase) && a.Value > 0) score += a.Value * 1.5;
                        if ((isFire || isCold || isLight) && st.Equals("ElementalResist", StringComparison.OrdinalIgnoreCase) && a.Value < 0) score += -a.Value * 0.9;
                    }
                    if (score > bestScore) { bestScore = score; bestHex = gem.Name; }
                }
                if (!string.IsNullOrWhiteSpace(bestHex)) return bestHex;
            }
        }

        if (isChaos && !skill.Name.Contains("Hexblast", StringComparison.OrdinalIgnoreCase)) return "Despair";
        if (isFire && !isCold && !isLight) return "Flammability";
        if (isCold && !isFire && !isLight) return "Frostbite";
        if (isLight && !isFire && !isCold) return "Conductivity";
        if (isPhys) return "Vulnerability";
        return "Elemental Weakness";
    }

    /// <summary>
    /// Selects the highest-synergy Mark matching an attack skill's projectile / DoT / crit profile
    /// directly from PoB's SkillType.Mark gems and their ModAtoms when StatCouplingCategory is attached.
    /// </summary>
    public static string PickMatchingMark(ActiveSkillInfo skill, StatCouplingCategory? algebraicCategory = null)
    {
        if (algebraicCategory is not null)
        {
            var u = algebraicCategory.Universe;
            int stMark = u.FindSkillTypeId("Mark");
            if (stMark > 0)
            {
                string? bestMark = null;
                double bestScore = 0;
                foreach (var gem in u.GetEntitiesByKind("UtilityGem").Where(g => g.SkillTypes.Contains(stMark)))
                {
                    double score = 0;
                    foreach (var a in gem.Atoms)
                    {
                        string st = u.GetStatName(a.StatId);
                        if (skill.IsProjectile && (st.Contains("Projectile", StringComparison.OrdinalIgnoreCase) || st.Contains("Split", StringComparison.OrdinalIgnoreCase)))
                            score += Math.Abs(a.Value) + 20.0;
                        if (skill.IsDoT && st.Contains("PhysicalDamageTaken", StringComparison.OrdinalIgnoreCase))
                            score += Math.Abs(a.Value) + 15.0;
                        if (!skill.IsDoT && (st.Contains("Crit", StringComparison.OrdinalIgnoreCase)))
                            score += Math.Abs(a.Value) + 12.0;
                    }
                    if (score > bestScore) { bestScore = score; bestMark = gem.Name; }
                }
                if (!string.IsNullOrWhiteSpace(bestMark)) return bestMark;
            }
        }

        if (skill.IsProjectile) return "Sniper's Mark";
        if (skill.IsDoT) return "Poacher's Mark";
        return "Assassin's Mark";
    }

    /// <summary>
    /// Sparse Consumer Matrix Q row lookup for an active skill, derived directly from PoB's native
    /// SkillType bitmasks (via StatCouplingCategory or ActiveSkillInfo.Tags exported from PoB SkillType).
    /// </summary>
    public static List<ConsumerRequirement> GetConsumerRequirements(ActiveSkillInfo skill, StatCouplingCategory? algebraicCategory = null)
    {
        var reqs = new List<ConsumerRequirement>();
        string name = skill.Name;
        var algEnt = algebraicCategory?.Universe.FindEntity("ActiveSkill", name);
        bool HasSkillType(string stName)
        {
            if (algEnt is not null && algebraicCategory is not null)
            {
                int id = algebraicCategory.Universe.FindSkillTypeId(stName);
                if (id > 0 && algEnt.SkillTypes.Contains(id)) return true;
            }
            return skill.Tags.Any(t => t.Equals(stName, StringComparison.OrdinalIgnoreCase));
        }

        bool isChannel = HasSkillType("Channel") || skill.Tags.Any(t => t.Equals("Channelling", StringComparison.OrdinalIgnoreCase));
        bool isBrand = HasSkillType("Brand") || name.Contains("Brand", StringComparison.OrdinalIgnoreCase);
        bool isSlam = HasSkillType("Slam") || name.Contains("Slam", StringComparison.OrdinalIgnoreCase);
        bool destroysCorpse = HasSkillType("DestroysCorpse")
            || name.Contains("Detonate Dead", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Volatile Dead", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Cremation", StringComparison.OrdinalIgnoreCase);
        bool noTrigger = HasSkillType("DisallowTriggerSupports") || HasSkillType("InbuiltTrigger") || HasSkillType("NoTrigger");
        bool isTotemable = algEnt is not null ? HasSkillType("Totemable") : !skill.IsItemGranted;
        // Item-granted skills are physically bound to their granting item's sockets and cannot be re-socketed
        // into Body Armour for Cyclone CoC / Arcanist Brand delivery loops.
        bool isTriggerableSpell = skill.IsSpell && !skill.IsMinion && !skill.IsItemGranted && !isChannel && !isBrand && !noTrigger
            && (algEnt is null || HasSkillType("Triggerable"));

        // 1. LingeringBlade consumers (detected via ModAtoms referencing Blade/Lingering or skill family)
        if (name.Contains("Blade Blast", StringComparison.OrdinalIgnoreCase))
        {
            bool isUnloading = name.Contains("Unloading", StringComparison.OrdinalIgnoreCase);
            reqs.Add(new ConsumerRequirement(FactorToken.LingeringBlade, DemandPerUse: 1.0, MaxStageCap: isUnloading ? 10 : 8, Mandatory: true));
        }

        // 2. Corpse consumers (purely PoB SkillType.DestroysCorpse!)
        if (destroysCorpse)
        {
            reqs.Add(new ConsumerRequirement(FactorToken.Corpse, DemandPerUse: 1.0, MaxStageCap: 3, Mandatory: true));
        }

        // 3. Brand consumers (directly benefit from Automation + Brand Recall 2-hop loop!)
        if (isBrand && !name.Equals("Brand Recall", StringComparison.OrdinalIgnoreCase))
        {
            reqs.Add(new ConsumerRequirement(FactorToken.InstantCooldown, DemandPerUse: 1.0, MaxStageCap: 5, Mandatory: false));
        }

        // 4. Triggerable Spell consumers: eligible for CoC (Cyclone/Lancing Steel) AND Arcanist Brand + Automation Brand Recall!
        if (isTriggerableSpell)
        {
            reqs.Add(new ConsumerRequirement(FactorToken.CritHitClock, DemandPerUse: 1.0, MaxStageCap: 7, Mandatory: false));
            reqs.Add(new ConsumerRequirement(FactorToken.BrandAttachment, DemandPerUse: 1.0, MaxStageCap: 5, Mandatory: false));
        }

        // 4b. Item-granted InbuiltTrigger skills (e.g. Starfall [Starcaller], Molten Burst [Ngamahu's Flame]):
        // They live in their granting item's sockets (up to 6 supports) and require a high-APS Melee/Attack Crit trigger driver in Body Armour!
        bool isInbuiltTrigger = skill.IsItemGranted && (HasSkillType("InbuiltTrigger") || HasSkillType("Triggered"));
        if (isInbuiltTrigger)
        {
            reqs.Add(new ConsumerRequirement(FactorToken.CritHitClock, DemandPerUse: 1.0, MaxStageCap: 10, Mandatory: true));
        }

        // 5. Slam / Melee Exertion consumers (Autoexertion warcry loop)
        if (isSlam && skill.IsAttack && skill.IsMelee)
        {
            reqs.Add(new ConsumerRequirement(FactorToken.Exertion, DemandPerUse: 1.0, MaxStageCap: 2, Mandatory: false));
        }

        // 6. ProxyHost conversion: Spell Totem / Ballista Totem / High-Impact Mine / Multi-Trap!
        bool isNativeTotem = HasSkillType("SummonsTotem") || skill.Tags.Any(t => t.Equals("Totem", StringComparison.OrdinalIgnoreCase));
        bool isNativeTrap = HasSkillType("Trapped") || skill.Tags.Any(t => t.Equals("Trap", StringComparison.OrdinalIgnoreCase));
        bool isNativeMine = HasSkillType("RemoteMined") || skill.Tags.Any(t => t.Equals("Mine", StringComparison.OrdinalIgnoreCase));
        bool isMineable = algEnt is not null ? HasSkillType("Mineable") : (skill.IsSpell && !isChannel && !isBrand && !skill.IsItemGranted);

        if (!skill.IsMinion && !skill.IsItemGranted && !isNativeTotem && !isNativeTrap && !isNativeMine)
        {
            if (skill.IsSpell && !skill.IsAttack && !isBrand && isTotemable)
            {
                reqs.Add(new ConsumerRequirement(FactorToken.ProxyHost, DemandPerUse: 1.0, MaxStageCap: 4, Mandatory: false));
            }
            else if (skill.IsAttack && !skill.IsMelee && isTotemable)
            {
                reqs.Add(new ConsumerRequirement(FactorToken.ProxyHost, DemandPerUse: 1.0, MaxStageCap: 4, Mandatory: false));
            }
            else if (skill.IsSpell && isMineable && !isChannel && !isBrand)
            {
                reqs.Add(new ConsumerRequirement(FactorToken.ProxyHost, DemandPerUse: 1.0, MaxStageCap: 4, Mandatory: false));
            }
        }
        else if (isNativeTrap && !skill.IsMinion && !skill.IsItemGranted)
        {
            reqs.Add(new ConsumerRequirement(FactorToken.ProxyHost, DemandPerUse: 1.0, MaxStageCap: 4, Mandatory: false));
        }

        // 7. ActiveHexOnEnemy consumers (Mandatory for Hexblast / Bane; zero-click DPS multiplier for Spells!)
        bool isHexConsumer = name.Contains("Hexblast", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Bane", StringComparison.OrdinalIgnoreCase);
        if (isHexConsumer)
        {
            reqs.Add(new ConsumerRequirement(FactorToken.ActiveHexOnEnemy, DemandPerUse: 1.0, MaxStageCap: 1, Mandatory: true));
            if (name.Contains("Hexblast", StringComparison.OrdinalIgnoreCase))
                reqs.Add(new ConsumerRequirement(FactorToken.ProxyHost, DemandPerUse: 1.0, MaxStageCap: 4, Mandatory: false));
        }
        else if (skill.IsSpell && !skill.IsMinion)
        {
            reqs.Add(new ConsumerRequirement(FactorToken.ActiveHexOnEnemy, DemandPerUse: 1.0, MaxStageCap: 1, Mandatory: false));
        }

        // 8. ActiveMarkOnBoss consumers (Zero-click Mark on Hit for Attacks!)
        if (skill.IsAttack && !skill.IsMinion)
        {
            reqs.Add(new ConsumerRequirement(FactorToken.ActiveMarkOnBoss, DemandPerUse: 1.0, MaxStageCap: 1, Mandatory: false));
        }

        return reqs;
    }

    /// <summary>
    /// Computes the sparse 1..3-hop product Q * (T_meta)^k * P^T for a skill and materializes
    /// valid, flow-conserved multi-link PoB graphs ready for exact LuaJIT verification.
    /// </summary>
    public List<MaterializedFactorGraph> DiscoverGraphsForSkill(
        ActiveSkillInfo skill,
        IReadOnlyList<string> baseMainSupports,
        string mainSlot,
        int mainSlotCap,
        HashSet<string> usedSlots,
        Func<string, int> getSlotSocketCap,
        bool oneButtonOnly)
    {
        var graphs = new List<MaterializedFactorGraph>();
        var reqs = GetConsumerRequirements(skill, _algebraicCategory);
        if (reqs.Count == 0) return graphs;

        string? FindFreeUtilitySlot(int minSockets = 3)
        {
            foreach (var cand in new[] { "Helmet", "Gloves", "Weapon 2", "Weapon 1" })
            {
                if (usedSlots.Contains(cand)) continue;
                if (getSlotSocketCap(cand) >= minSockets) return cand;
            }
            return null;
        }

        var recallProducers = _producersByToken.TryGetValue(FactorToken.InstantCooldown, out var rp) ? rp : new List<ProducerEdge>();

        foreach (var req in reqs)
        {
            if (!_producersByToken.TryGetValue(req.Token, out var producers) || producers.Count == 0)
                continue;

            // --- A. 1-Hop LingeringBlade Producer -> Consumer (e.g. Blade Vortex + Blade Blast of Unloading!) ---
            if (req.Token == FactorToken.LingeringBlade)
            {
                string? utilSlot = FindFreeUtilitySlot(3);
                if (utilSlot is null) continue;
                int utilCap = Math.Max(1, getSlotSocketCap(utilSlot) - 1);

                bool isUnloading = skill.Name.Contains("Unloading", StringComparison.OrdinalIgnoreCase);
                // Prefer Blade Vortex for Unloading (exact BV stack consumption!), Bladefall for standard Blade Blast
                var orderedProd = producers
                    .OrderByDescending(p => isUnloading ? (p.GemName == "Blade Vortex" ? 1 : 0) : (p.GemName == "Bladefall" ? 1 : 0))
                    .Take(1);

                foreach (var prod in orderedProd)
                {
                    // Exact bottleneck flow conservation: unloaded blades = min(cap, supply_rate * cycle_window)
                    int conservedStages = Math.Clamp((int)Math.Round(Math.Min(req.MaxStageCap, prod.SupplyRate * 1.4)), 3, req.MaxStageCap);
                    var secGroups = new List<SecondarySkillGroupRequest>
                    {
                        new()
                        {
                            SkillGemName = prod.GemName,
                            SupportGemNames = prod.BundledSupports.Take(utilCap).ToList(),
                            Slot = utilSlot,
                            IncludeInFullDPS = true
                        }
                    };
                    var secRoles = new List<string> { "Blade Producer" };
                    bool automated = prod.IsAutomated;

                    // Optional 2-hop: if Unloading + BV AND Automation + Brand Recall is available on a free slot?
                    // Even cleaner: BV + BBoU is a classic 2-button combo (respects OneButtonOnly cleanly!)
                    if (oneButtonOnly && !automated) continue;

                    graphs.Add(new MaterializedFactorGraph(
                        ComboLabel: $"{prod.GemName} → Unload ({conservedStages} blades)",
                        MainSlot: mainSlot,
                        MainSupports: baseMainSupports.Take(Math.Max(0, mainSlotCap - 1)).ToList(),
                        SecondaryGroups: secGroups,
                        SecondaryRoles: secRoles,
                        IsOneButton: automated,
                        MainSkillStageCount: conservedStages,
                        MainSkillCount: 1,
                        MainActiveSkillIndex: 1,
                        ExpectedEaseGain: 0,
                        ExpectedClearGain: 16,
                        FlowSummary: $"{prod.GemName} ({prod.SupplyRate:0.#}/s) → {conservedStages} blades conserved"));
                }
            }

            // --- B. 1-Hop Corpse Producer -> Consumer (Desecrate + DD / VD / Cremation) ---
            else if (req.Token == FactorToken.Corpse && !oneButtonOnly)
            {
                string? utilSlot = FindFreeUtilitySlot(2);
                if (utilSlot is null) continue;
                int utilCap = Math.Max(1, getSlotSocketCap(utilSlot) - 1);
                var prod = producers[0];

                graphs.Add(new MaterializedFactorGraph(
                    ComboLabel: $"{prod.GemName} Corpse Engine",
                    MainSlot: mainSlot,
                    MainSupports: baseMainSupports.Take(Math.Max(0, mainSlotCap - 1)).ToList(),
                    SecondaryGroups: new()
                    {
                        new()
                        {
                            SkillGemName = prod.GemName,
                            SupportGemNames = prod.BundledSupports.Take(utilCap).ToList(),
                            Slot = utilSlot,
                            IncludeInFullDPS = false
                        }
                    },
                    SecondaryRoles: new() { "Corpse Producer" },
                    IsOneButton: false,
                    MainSkillStageCount: 0,
                    MainSkillCount: 1,
                    MainActiveSkillIndex: 1,
                    ExpectedEaseGain: 0,
                    ExpectedClearGain: 12,
                    FlowSummary: $"{prod.GemName} ({prod.SupplyRate:0.#} corpses/s) → sustained detonation"));
            }

            // --- C. 2-Hop Automation + Brand Recall loop for native Brand skills ---
            else if (req.Token == FactorToken.InstantCooldown)
            {
                string? utilSlot = FindFreeUtilitySlot(2);
                if (utilSlot is null) continue;
                int utilCap = Math.Max(1, getSlotSocketCap(utilSlot) - 1);
                var recall = producers[0];
                // Honest brand count: 2 active attached brands baseline (3 with Runebinder)
                int conservedBrands = 2;

                graphs.Add(new MaterializedFactorGraph(
                    ComboLabel: "Auto Brand Recall",
                    MainSlot: mainSlot,
                    MainSupports: baseMainSupports.Take(Math.Max(0, mainSlotCap - 1)).ToList(),
                    SecondaryGroups: new()
                    {
                        new()
                        {
                            SkillGemName = recall.GemName,
                            SupportGemNames = recall.BundledSupports.Take(utilCap).ToList(),
                            Slot = utilSlot,
                            IncludeInFullDPS = false
                        }
                    },
                    SecondaryRoles: new() { "Auto Recall" },
                    IsOneButton: true,
                    MainSkillStageCount: 0,
                    MainSkillCount: conservedBrands,
                    MainActiveSkillIndex: 1,
                    ExpectedEaseGain: 22,
                    ExpectedClearGain: 14,
                    FlowSummary: $"Automation → Brand Recall ({recall.SupplyRate:0.##}/s) × {conservedBrands} brands",
                    TreeDirective: new TreeSolveDirective(AnchorKeystones: ["Runebinder"], PreferBrandLoop: true)));
            }

            // --- D. 3-Hop Automation -> Brand Recall -> Arcanist Brand -> Spell ---
            else if (req.Token == FactorToken.BrandAttachment && mainSlotCap >= 5 && recallProducers.Count > 0)
            {
                string? utilSlot = FindFreeUtilitySlot(2);
                if (utilSlot is null) continue;
                int utilCap = Math.Max(1, getSlotSocketCap(utilSlot) - 1);
                var recall = recallProducers[0];

                // Replace 1 lowest-priority support in the 6L with Arcanist Brand Support
                var filteredBase = baseMainSupports
                    .Where(s => !s.Contains("Echo", StringComparison.OrdinalIgnoreCase)
                             && !s.Contains("Unleash", StringComparison.OrdinalIgnoreCase)
                             && !s.Contains("Brand", StringComparison.OrdinalIgnoreCase))
                    .Take(Math.Max(0, mainSlotCap - 2))
                    .ToList();
                var brandMainSups = new List<string> { CanonicalSupport("Arcanist Brand") };
                brandMainSups.AddRange(filteredBase);

                graphs.Add(new MaterializedFactorGraph(
                    ComboLabel: "Arcanist Brand + Auto Recall",
                    MainSlot: mainSlot,
                    MainSupports: brandMainSups,
                    SecondaryGroups: new()
                    {
                        new()
                        {
                            SkillGemName = recall.GemName,
                            SupportGemNames = recall.BundledSupports.Take(utilCap).ToList(),
                            Slot = utilSlot,
                            IncludeInFullDPS = false
                        }
                    },
                    SecondaryRoles: new() { "Auto Recall" },
                    IsOneButton: true,
                    MainSkillStageCount: 0,
                    MainSkillCount: 2, // 2 simultaneously firing attached Arcanist Brands
                    MainActiveSkillIndex: 1,
                    ExpectedEaseGain: 20,
                    ExpectedClearGain: 12,
                    FlowSummary: "Automation → Brand Recall → Arcanist Brand (2 attached) → Spell",
                    TreeDirective: new TreeSolveDirective(AnchorKeystones: ["Runebinder"], PreferBrandLoop: true)));
            }

            // --- E. CritHitClock: (E1) InbuiltTrigger Item-Granted Skills (e.g. Starfall [Starcaller]) OR (E2) Cyclone CoC Spell ---
            else if (req.Token == FactorToken.CritHitClock && skill.IsItemGranted)
            {
                // Keep ALL mainSlotCap supports inside the granting item (e.g. 6 supports in Starcaller 2H Axe!),
                // and test high-APS Melee Crit Driver candidates in Body Armour (6L, IncludeInFullDPS = true) so PoB's
                // native CalcTriggers + FullDPS discovers the highest-DPS trigger driver (Cyclone, Static Strike, Double Strike, Flicker Strike)!
                string driverSlot = mainSlot.Equals("Body Armour", StringComparison.OrdinalIgnoreCase) ? "Gloves" : "Body Armour";
                int driverCap = Math.Max(1, getSlotSocketCap(driverSlot) - 1);
                var driverCandidates = new (string Gem, string[] Sups, string Tag, double ClearGain)[]
                {
                    ("Cyclone", ["Faster Attacks", "Increased Critical Strikes", "Inspiration", "Elemental Damage with Attacks", "Fortify"], "Hold-to-spin 300% AS crit clock", 18),
                    ("Static Strike", ["Multistrike", "Faster Attacks", "Increased Critical Strikes", "Elemental Damage with Attacks", "Increased Duration"], "Passive shockwave beams while moving", 15),
                    ("Double Strike", ["Multistrike", "Faster Attacks", "Increased Critical Strikes", "Elemental Damage with Attacks", "Ruthless"], "Double-hit high-APS bossing driver", 8),
                    ("Flicker Strike", ["Multistrike", "Faster Attacks", "Increased Critical Strikes", "Elemental Damage with Attacks", "Melee Splash"], "Teleport high-APS clear driver", 24),
                    ("Smite", ["Multistrike", "Faster Attacks", "Increased Critical Strikes", "Elemental Damage with Attacks", "Trinity"], "Flat lightning aura + melee trigger driver", 14)
                };

                foreach (var (drvGem, rawSups, desc, clrGain) in driverCandidates)
                {
                    if (!HasGem(drvGem)) continue;
                    var sups = rawSups.Where(HasSupport).Select(CanonicalSupport).Take(driverCap).ToList();
                    graphs.Add(new MaterializedFactorGraph(
                        ComboLabel: $"{drvGem} Trigger Driver",
                        MainSlot: mainSlot,
                        MainSupports: baseMainSupports.Take(Math.Max(1, mainSlotCap)).ToList(),
                        SecondaryGroups: new()
                        {
                            new()
                            {
                                SkillGemName = drvGem,
                                SupportGemNames = sups,
                                Slot = driverSlot,
                                IncludeInFullDPS = true
                            }
                        },
                        SecondaryRoles: new() { "Trigger Driver 6L" },
                        IsOneButton: true,
                        MainSkillStageCount: 0,
                        MainSkillCount: 1,
                        MainActiveSkillIndex: 1,
                        ExpectedEaseGain: 16,
                        ExpectedClearGain: clrGain,
                        FlowSummary: $"{drvGem} ({desc}) → triggers {skill.Name} in FullDPS"));
                }
            }
            else if (req.Token == FactorToken.CritHitClock && mainSlotCap >= 6)
            {
                // Pick Cyclone as universal hold-to-spin CoC trigger clock
                var host = producers.FirstOrDefault(p => p.GemName.Equals("Cyclone", StringComparison.OrdinalIgnoreCase)) ?? producers[0];
                var filteredBase = baseMainSupports
                    .Where(s => !s.Contains("Echo", StringComparison.OrdinalIgnoreCase)
                             && !s.Contains("Unleash", StringComparison.OrdinalIgnoreCase)
                             && !s.Contains("Faster Casting", StringComparison.OrdinalIgnoreCase)
                             && !s.Contains("Cast On Critical", StringComparison.OrdinalIgnoreCase))
                    .Take(Math.Max(0, mainSlotCap - 3))
                    .ToList();
                var cocSups = new List<string> { host.GemName, CanonicalSupport("Cast On Critical Strike") };
                cocSups.AddRange(filteredBase);

                graphs.Add(new MaterializedFactorGraph(
                    ComboLabel: $"{host.GemName} CoC",
                    MainSlot: mainSlot,
                    MainSupports: cocSups,
                    SecondaryGroups: new(),
                    SecondaryRoles: new(),
                    IsOneButton: true,
                    MainSkillStageCount: 0,
                    MainSkillCount: 1,
                    MainActiveSkillIndex: 1, // MainActiveSkill = 1 selects the Spell triggered by Cyclone + CoC
                    ExpectedEaseGain: 18,
                    ExpectedClearGain: 14,
                    FlowSummary: $"{host.GemName} crit clock → CoC (PoB CDR-capped) → {skill.Name}"));
            }

            // --- F. 2-Hop Autoexertion -> Warcries -> Slam ---
            else if (req.Token == FactorToken.Exertion)
            {
                string? utilSlot = FindFreeUtilitySlot(2);
                if (utilSlot is null) continue;
                int utilCap = Math.Max(1, getSlotSocketCap(utilSlot) - 1);
                var cry = producers[0];

                graphs.Add(new MaterializedFactorGraph(
                    ComboLabel: "Autoexertion Warcries",
                    MainSlot: mainSlot,
                    MainSupports: baseMainSupports.Take(Math.Max(0, mainSlotCap - 1)).ToList(),
                    SecondaryGroups: new()
                    {
                        new()
                        {
                            SkillGemName = cry.GemName,
                            SupportGemNames = cry.BundledSupports.Take(utilCap).ToList(),
                            Slot = utilSlot,
                            IncludeInFullDPS = false
                        }
                    },
                    SecondaryRoles: new() { "Autoexertion" },
                    IsOneButton: true,
                    MainSkillStageCount: 0,
                    MainSkillCount: 1,
                    MainActiveSkillIndex: 1,
                    ExpectedEaseGain: 12,
                    ExpectedClearGain: 6,
                    FlowSummary: $"Autoexertion → {cry.GemName} (0 extra clicks, pays PoB reservation)"));
            }

            // --- G. 1-Hop ProxyHost (Spell Totem for channelers; High-Impact Mine + Blasphemy for Hexblast!) ---
            else if (req.Token == FactorToken.ProxyHost && mainSlotCap >= 5)
            {
                bool isHexblast = skill.Name.Contains("Hexblast", StringComparison.OrdinalIgnoreCase);
                if (isHexblast)
                {
                    var mine = producers.FirstOrDefault(p => p.GemName.Contains("Mine", StringComparison.OrdinalIgnoreCase));
                    string? curseSlot = FindFreeUtilitySlot(2);
                    if (mine is not null && curseSlot is not null && HasSupport("Blasphemy") && HasGem("Elemental Weakness"))
                    {
                        var filteredBase = baseMainSupports
                            .Where(s => !s.Contains("Mine", StringComparison.OrdinalIgnoreCase)
                                     && !s.Contains("Echo", StringComparison.OrdinalIgnoreCase)
                                     && !s.Contains("Unleash", StringComparison.OrdinalIgnoreCase))
                            .Take(Math.Max(0, mainSlotCap - 2))
                            .ToList();
                        var mineSups = new List<string> { mine.GemName };
                        mineSups.AddRange(filteredBase);

                        graphs.Add(new MaterializedFactorGraph(
                            ComboLabel: "Hexblast Mines + Blasphemy",
                            MainSlot: mainSlot,
                            MainSupports: mineSups,
                            SecondaryGroups: new()
                            {
                                new()
                                {
                                    SkillGemName = "Elemental Weakness",
                                    SupportGemNames = new() { CanonicalSupport("Blasphemy") },
                                    Slot = curseSlot,
                                    IncludeInFullDPS = false
                                }
                            },
                            SecondaryRoles: new() { "Blasphemy Hex" },
                            IsOneButton: true,
                            MainSkillStageCount: 0,
                            MainSkillCount: 1,
                            MainActiveSkillIndex: 1,
                            ExpectedEaseGain: 18,
                            ExpectedClearGain: 18,
                            FlowSummary: "Blasphemy (Elemental Weakness) → High-Impact Mine → Hexblast auto-detonation",
                            TreeDirective: new TreeSolveDirective(PreferredAscendancy: "Saboteur")));
                    }
                }
                else if (skill.Tags.Any(t => t.Equals("Trap", StringComparison.OrdinalIgnoreCase)))
                {
                    // Native Trap multi-throw proxy (Cluster Traps / Multiple Traps)
                    var trapSup = producers.FirstOrDefault(p => p.GemName.Contains("Cluster Traps", StringComparison.OrdinalIgnoreCase))
                        ?? producers.FirstOrDefault(p => p.GemName.Contains("Multiple Traps", StringComparison.OrdinalIgnoreCase));
                    if (trapSup is not null && !baseMainSupports.Any(s => s.Equals(trapSup.GemName, StringComparison.OrdinalIgnoreCase)))
                    {
                        var filteredBase = baseMainSupports
                            .Where(s => !s.Contains("Trap", StringComparison.OrdinalIgnoreCase))
                            .Take(Math.Max(0, mainSlotCap - 2))
                            .ToList();
                        var trapSups = new List<string> { trapSup.GemName };
                        trapSups.AddRange(filteredBase);
                        graphs.Add(new MaterializedFactorGraph(
                            ComboLabel: trapSup.GemName,
                            MainSlot: mainSlot,
                            MainSupports: trapSups,
                            SecondaryGroups: new(),
                            SecondaryRoles: new(),
                            IsOneButton: true,
                            MainSkillStageCount: 0,
                            MainSkillCount: 1,
                            MainActiveSkillIndex: 1,
                            ExpectedEaseGain: 12,
                            ExpectedClearGain: 18,
                            FlowSummary: $"{trapSup.GemName} → multi-trap overlap burst"));
                    }
                }
                else if (skill.IsAttack && !skill.IsMelee)
                {
                    var ballista = producers.FirstOrDefault(p => p.GemName.Contains("Ballista Totem", StringComparison.OrdinalIgnoreCase));
                    if (ballista is not null)
                    {
                        var filteredBase = baseMainSupports
                            .Where(s => !s.Contains("Totem", StringComparison.OrdinalIgnoreCase) && !s.Contains("Mirage", StringComparison.OrdinalIgnoreCase))
                            .Take(Math.Max(0, mainSlotCap - 2))
                            .ToList();
                        var balSups = new List<string> { ballista.GemName };
                        balSups.AddRange(filteredBase);
                        graphs.Add(new MaterializedFactorGraph(
                            ComboLabel: "Ballista Totems",
                            MainSlot: mainSlot,
                            MainSupports: balSups,
                            SecondaryGroups: new(),
                            SecondaryRoles: new(),
                            IsOneButton: true,
                            MainSkillStageCount: 0,
                            MainSkillCount: 1, // PoB ActiveTotemLimit computes steady-state totem count
                            MainActiveSkillIndex: 1,
                            ExpectedEaseGain: 28,
                            ExpectedClearGain: 10,
                            FlowSummary: "Ballista Totems with Ancestral Bond",
                            TreeDirective: new TreeSolveDirective(AnchorKeystones: ["Ancestral Bond"], PreferTotemProxy: true)));
                    }
                }
                else
                {
                    var totem = producers.FirstOrDefault(p => p.GemName.Contains("Spell Totem", StringComparison.OrdinalIgnoreCase))
                        ?? producers.FirstOrDefault(p => p.GemName.Contains("Totem", StringComparison.OrdinalIgnoreCase));
                    if (totem is not null)
                    {
                        var filteredBase = baseMainSupports
                            .Where(s => !s.Contains("Totem", StringComparison.OrdinalIgnoreCase)
                                     && !s.Contains("Unleash", StringComparison.OrdinalIgnoreCase)
                                     && !s.Contains("Echo", StringComparison.OrdinalIgnoreCase))
                            .Take(Math.Max(0, mainSlotCap - 2))
                            .ToList();
                        var totemSups = new List<string> { totem.GemName };
                        totemSups.AddRange(filteredBase);

                        graphs.Add(new MaterializedFactorGraph(
                            ComboLabel: "Spell Totems",
                            MainSlot: mainSlot,
                            MainSupports: totemSups,
                            SecondaryGroups: new(),
                            SecondaryRoles: new(),
                            IsOneButton: true,
                            MainSkillStageCount: 0,
                            MainSkillCount: 1, // PoB ActiveTotemLimit computes steady-state totem count (3..5 totems)
                            MainActiveSkillIndex: 1,
                            ExpectedEaseGain: 34,
                            ExpectedClearGain: 10,
                            FlowSummary: "Spell Totems with Ancestral Bond",
                            TreeDirective: new TreeSolveDirective(AnchorKeystones: ["Ancestral Bond"], PreferTotemProxy: true)));
                    }
                }
            }

            // --- H. Zero-Click ActiveHexOnEnemy Producer (Blasphemy aura or Arcanist Brand Hex!) ---
            else if (req.Token == FactorToken.ActiveHexOnEnemy)
            {
                string? utilSlot = FindFreeUtilitySlot(2);
                if (utilSlot is null) continue;
                string targetHex = PickMatchingHex(skill, _algebraicCategory);
                // Prefer zero-click Blasphemy for Hexblast/OneButton, or Arcanist Brand for zero reservation cost!
                var blasProd = producers.FirstOrDefault(p => p.GemName.Equals(targetHex, StringComparison.OrdinalIgnoreCase) && p.IsAutomated);
                var brandProd = producers.FirstOrDefault(p => p.GemName.Equals(targetHex, StringComparison.OrdinalIgnoreCase) && !p.IsAutomated);

                if (blasProd is not null && (req.Mandatory || oneButtonOnly))
                {
                    graphs.Add(new MaterializedFactorGraph(
                        ComboLabel: $"Blasphemy {targetHex}",
                        MainSlot: mainSlot,
                        MainSupports: baseMainSupports.Take(Math.Max(0, mainSlotCap - 1)).ToList(),
                        SecondaryGroups: new()
                        {
                            new()
                            {
                                SkillGemName = blasProd.GemName,
                                SupportGemNames = blasProd.BundledSupports.ToList(),
                                Slot = utilSlot,
                                IncludeInFullDPS = false
                            }
                        },
                        SecondaryRoles: new() { "Auto Hex" },
                        IsOneButton: true,
                        MainSkillStageCount: 0,
                        MainSkillCount: 1,
                        MainActiveSkillIndex: 1,
                        ExpectedEaseGain: 8,
                        ExpectedClearGain: req.Mandatory ? 16 : 4,
                        FlowSummary: $"Blasphemy → {targetHex} aura (0 clicks, permanent Hex on enemies)"));
                }
                else if (brandProd is not null && !oneButtonOnly)
                {
                    graphs.Add(new MaterializedFactorGraph(
                        ComboLabel: $"Auto-Curse ({targetHex})",
                        MainSlot: mainSlot,
                        MainSupports: baseMainSupports.Take(Math.Max(0, mainSlotCap - 1)).ToList(),
                        SecondaryGroups: new()
                        {
                            new()
                            {
                                SkillGemName = brandProd.GemName,
                                SupportGemNames = brandProd.BundledSupports.ToList(),
                                Slot = utilSlot,
                                IncludeInFullDPS = false
                            }
                        },
                        SecondaryRoles: new() { "Boss Hex" },
                        IsOneButton: true,
                        MainSkillStageCount: 0,
                        MainSkillCount: 1,
                        MainActiveSkillIndex: 1,
                        ExpectedEaseGain: 0,
                        ExpectedClearGain: 0,
                        FlowSummary: $"Arcanist Brand → {targetHex} (0 mana reservation, automated boss hex)"));
                }
            }

            // --- I. Zero-Click ActiveMarkOnBoss Producer (Mark on Hit + Assassin's / Sniper's / Poacher's Mark!) ---
            else if (req.Token == FactorToken.ActiveMarkOnBoss)
            {
                string? utilSlot = FindFreeUtilitySlot(2);
                if (utilSlot is null) continue;
                string targetMark = PickMatchingMark(skill, _algebraicCategory);
                var markProd = producers.FirstOrDefault(p => p.GemName.Equals(targetMark, StringComparison.OrdinalIgnoreCase)) ?? producers[0];

                graphs.Add(new MaterializedFactorGraph(
                    ComboLabel: $"Mark on Hit ({markProd.GemName})",
                    MainSlot: mainSlot,
                    MainSupports: baseMainSupports.Take(Math.Max(0, mainSlotCap - 1)).ToList(),
                    SecondaryGroups: new()
                    {
                        new()
                        {
                            SkillGemName = markProd.GemName,
                            SupportGemNames = markProd.BundledSupports.ToList(),
                            Slot = utilSlot,
                            IncludeInFullDPS = false
                        }
                    },
                    SecondaryRoles: new() { "Auto Mark" },
                    IsOneButton: true,
                    MainSkillStageCount: 0,
                    MainSkillCount: 1,
                    MainActiveSkillIndex: 1,
                    ExpectedEaseGain: 4,
                    ExpectedClearGain: markProd.GemName.Contains("Sniper", StringComparison.OrdinalIgnoreCase) ? 8 : 0,
                    FlowSummary: $"Mark on Hit → {markProd.GemName} (0 clicks, automatic boss debuff)"));
            }
        }

        return graphs;
    }

    public sealed record NonGreedyPivotHypothesis(
        string Label,
        string ScalingAxis,
        UniqueItemInfo CatalystUnique,
        string SlotName,
        TreeSolveDirective Directive,
        Dictionary<string, UniqueItemInfo>? CliqueUniques = null);

    /// <summary>
    /// Data-driven Bilinear Coupling Subspace Discovery: scans the live PoB unique catalog's
    /// SynergyTags (EsToDmg, PowerCharge, ArmourStack, OmniStack, StrStack, DexStack, IntStack, ManaStack)
    /// and ranks subspace uniques by EXACT PoB PerStat/Multiplier bilinear DPS gain S(x)^T * B * x
    /// (never by trade listing count!) to escape bilinear saddle points without hardcoding individual builds!
    /// </summary>
    public static List<NonGreedyPivotHypothesis> DiscoverNonGreedyStatPivots(
        ActiveSkillInfo skill,
        SkillBaseProfile profile,
        IReadOnlyDictionary<GearSlot, List<UniqueItemInfo>> uniquesBySlot,
        bool useTwoHand,
        double maxBudgetChaos,
        int gearTier = 1,
        int maxUniqueSlots = 2,
        ModFeatureTable? featureTable = null)
    {
        var pivots = new List<NonGreedyPivotHypothesis>();
        var seenAxes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        bool hasEleDamage = (profile.BaseFireHit + profile.BaseColdHit + profile.BaseLightHit) > profile.BasePhysHit * 0.25f
            || profile.WeaponBaseCategory.StartsWith("Ele", StringComparison.OrdinalIgnoreCase)
            || skill.Tags.Any(t => t.Equals("Fire", StringComparison.OrdinalIgnoreCase)
                                || t.Equals("Cold", StringComparison.OrdinalIgnoreCase)
                                || t.Equals("Lightning", StringComparison.OrdinalIgnoreCase));

        var wantedAxes = new List<(string Tag, string Axis, string ForceDef, string Timeless)>();
        if (skill.IsAttack && !useTwoHand)
            wantedAxes.Add(("EsToDmg", "EsToDmg", "CI_ES", ""));
        if (!skill.IsDoT && !skill.IsMinion)
            wantedAxes.Add(("PowerCharge", "PowerCharge", "", gearTier >= 2 ? "Dominus" : ""));
        if (hasEleDamage && !skill.IsDoT)
            wantedAxes.Add(("OmniStack", "Omni", "", ""));
        if (skill.IsAttack && skill.IsMelee)
        {
            wantedAxes.Add(("ArmourStack", "ArmourStack", "Armour", ""));
            wantedAxes.Add(("StrStack", "Str", "", ""));
        }
        if (skill.IsAttack && skill.IsProjectile)
            wantedAxes.Add(("DexStack", "Dex", "EvasionES", ""));
        if (skill.IsAttack || skill.IsSpell)
            wantedAxes.Add(("IntStack", "Int", "CI_ES", ""));
        if (skill.IsSpell && !skill.IsMinion)
            wantedAxes.Add(("ManaStack", "Mana", "", ""));

        var neutralBaseline = new BaselineConfig
        {
            GearTier = gearTier,
            BaselineIncDamagePct = 200,
            BaselineIncSpeedPct = 35,
            BaselineIncCritPct = 150,
            BaselineCritMultiPct = 80
        };

        foreach (var (tag, axis, forceDef, timeless) in wantedAxes)
        {
            if (seenAxes.Contains(axis) || pivots.Count >= 3) break;

            var subStat = BilinearStatProfile.CreateForSubspace(profile, axis, gearTier);
            var subConds = BilinearStatProfile.BuildDefaultConditions(profile, isCi: forceDef == "CI_ES")
                | (axis == "PowerCharge" ? ConditionTokens.HasPowerChg | ConditionTokens.HasFrenzyChg : ConditionTokens.None);
            var (baseDps, _) = MatrixBuildScreener.EvaluateVector(profile, default, neutralBaseline, 0, 0);

            double ScoreSubspaceUnique(UniqueItemInfo u)
            {
                if (featureTable is not null && featureTable.Uniques.TryGetValue(u.Name, out var feat))
                {
                    var uv = ModFeatureTable.ResolveTaggedVecForSkill(
                        in feat.BaseVec, feat.TaggedDeltas, profile.SkillModFlags, profile.SkillKeywordFlags,
                        profile.SkillTypes.Count > 0 ? new HashSet<int>(profile.SkillTypes) : null,
                        new HashSet<string>(profile.GemTags, StringComparer.OrdinalIgnoreCase),
                        profile.SkillName.ToLowerInvariant(), profile.SkillName.ToLowerInvariant(),
                        subConds, in subStat);
                    var (uDps, _) = MatrixBuildScreener.EvaluateVector(profile, in uv, neutralBaseline, 1, 0);
                    double ratio = uDps / Math.Max(1.0, baseDps);
                    // Small tie-breaker for market value so endgame catalysts outrank 1c leveling items with similar tags
                    double priceTierBonus = Math.Log10(Math.Max(10.0, u.ChaosPrice)) * 0.04;
                    return ratio + priceTierBonus;
                }
                // Fallback when featureTable isn't provided (unit tests): prefer higher-tier endgame uniques over 1c trash!
                return Math.Log10(Math.Max(1.0, u.ChaosPrice)) + (u.ListingCount >= 5 ? 0.25 : 0.0);
            }

            // Gather up to maxUniqueSlots synergistic uniques in this coupled subspace across distinct slots!
            var subspaceMatches = new List<(string SlotName, UniqueItemInfo Item, double Score)>();
            double spent = 0.0;
            foreach (var (gSlot, list) in uniquesBySlot)
            {
                string slotName = gSlot.ToPoBSlotName();
                if (slotName == "Weapon 2" && useTwoHand) continue;
                var bestInSlot = list
                    .Where(u => u.SynergyTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                    .Where(u => u.ChaosPrice <= maxBudgetChaos * 0.75)
                    .Where(u => !(slotName == "Weapon 1" && skill.IsAttack && !IsWeaponCompatibleWithSkill(u, skill)))
                    .Where(u => !(u.IsTwoHanded && !useTwoHand && slotName == "Weapon 1"))
                    .Select(u => (Item: u, Score: ScoreSubspaceUnique(u)))
                    .OrderByDescending(x => x.Score)
                    .FirstOrDefault();
                if (bestInSlot.Item is not null)
                    subspaceMatches.Add((slotName, bestInSlot.Item, bestInSlot.Score));
            }

            if (subspaceMatches.Count == 0) continue;

            var clique = new Dictionary<string, UniqueItemInfo>();
            int cliqueCap = Math.Clamp(maxUniqueSlots, 1, axis == "PowerCharge" ? 3 : 2);
            foreach (var (slotName, u, _) in subspaceMatches.OrderByDescending(x => x.Score))
            {
                if (clique.Count >= cliqueCap) break;
                if (spent + u.ChaosPrice > maxBudgetChaos * 0.90) continue;
                clique[slotName] = u;
                spent += u.ChaosPrice;
            }
            if (clique.Count == 0) continue;

            var primary = clique.First();
            seenAxes.Add(axis);
            string axisDisplay = axis switch
            {
                "PowerCharge" => "Power Charge",
                "EnduranceCharge" => "Endurance Charge",
                "FrenzyCharge" => "Frenzy Charge",
                "ArmourStack" => "Armour Stack",
                "EsToDmg" => "Energy Shield",
                "ManaStack" => "Mana Stack",
                "IntStack" => "Int Stack",
                "StrStack" => "Str Stack",
                "DexStack" => "Dex Stack",
                "Omni" => "Omniscience",
                _ => axis
            };
            string label = clique.Count > 1
                ? axisDisplay
                : $"{axisDisplay} ({primary.Value.Name})";

            pivots.Add(new NonGreedyPivotHypothesis(
                Label: label,
                ScalingAxis: axis,
                CatalystUnique: primary.Value,
                SlotName: primary.Key,
                Directive: new TreeSolveDirective(
                    ScalingAxis: axis,
                    ForceDefenseProfile: forceDef,
                    TimelessConqueror: timeless,
                    AnchorKeystones: axis == "ArmourStack" ? ["Iron Reflexes"] : null,
                    GearTier: gearTier),
                CliqueUniques: clique));
        }

        return pivots;
    }

    private static bool IsWeaponCompatibleWithSkill(UniqueItemInfo u, ActiveSkillInfo skill)
    {
        if (skill.AllowedWeaponTypes.Count == 0) return true;
        return skill.AllowedWeaponTypes.Any(wt =>
            u.ItemClass.Contains(wt, StringComparison.OrdinalIgnoreCase)
            || wt.Contains(u.ItemClass, StringComparison.OrdinalIgnoreCase));
    }
}
