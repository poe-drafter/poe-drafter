namespace PoESlotOptimizer.Core.Models;

public enum FrontierAxisMode
{
    AllRounder = 0,
    ChillMapper = 1,
    DpsVsCost = 2,
    DpsVsEhp = 3,
    ScalingVsDpsPerChaos = 4
}

public enum GearSlot
{
    Weapon1 = 0,
    Weapon2 = 1,
    Helmet = 2,
    BodyArmour = 3,
    Gloves = 4,
    Boots = 5,
    Belt = 6,
    Amulet = 7,
    Ring1 = 8,
    Ring2 = 9
}

public static class GearSlotExtensions
{
    public static string ToPoBSlotName(this GearSlot slot) => slot switch
    {
        GearSlot.Weapon1 => "Weapon 1",
        GearSlot.Weapon2 => "Weapon 2",
        GearSlot.Helmet => "Helmet",
        GearSlot.BodyArmour => "Body Armour",
        GearSlot.Gloves => "Gloves",
        GearSlot.Boots => "Boots",
        GearSlot.Belt => "Belt",
        GearSlot.Amulet => "Amulet",
        GearSlot.Ring1 => "Ring 1",
        GearSlot.Ring2 => "Ring 2",
        _ => "Weapon 1"
    };

    public static GearSlot? FromPoBSlotName(string? name) => name?.Trim() switch
    {
        "Weapon 1" or "Weapon" => GearSlot.Weapon1,
        "Weapon 2" or "Offhand" or "Shield" or "Quiver" => GearSlot.Weapon2,
        "Helmet" => GearSlot.Helmet,
        "Body Armour" => GearSlot.BodyArmour,
        "Gloves" => GearSlot.Gloves,
        "Boots" => GearSlot.Boots,
        "Belt" => GearSlot.Belt,
        "Amulet" => GearSlot.Amulet,
        "Ring 1" or "Ring" => GearSlot.Ring1,
        "Ring 2" => GearSlot.Ring2,
        _ => null
    };
}

/// <summary>
/// Active skill gem exported directly from PoB Community's live data.gems table.
/// </summary>
public sealed class ActiveSkillInfo
{
    public string GemId { get; set; } = "";
    public string Name { get; set; } = "";
    public string GrantedEffectId { get; set; } = "";
    public int Color { get; set; } // 1=Str, 2=Dex, 3=Int
    public bool IsAttack { get; set; }
    public bool IsSpell { get; set; }
    public bool IsMelee { get; set; }
    public bool IsProjectile { get; set; }
    public bool IsArea { get; set; }
    public bool IsMinion { get; set; }
    public bool IsDoT { get; set; }
    public bool IsRetaliation { get; set; }
    /// <summary>When non-empty, this skill is granted by a unique item (e.g. Death's Oath -> Death Aura, The Whispering Ice -> Icestorm).</summary>
    public string GrantedByUniqueName { get; set; } = "";
    public string GrantedBySlot { get; set; } = "";
    public string GrantedSkillId { get; set; } = "";
    public int GrantedSkillLevel { get; set; }
    public bool IsItemGranted => !string.IsNullOrWhiteSpace(GrantedByUniqueName);
    public List<string> AllowedWeaponTypes { get; set; } = new();
    public List<string> Tags { get; set; } = new();
    public double ChaosPrice { get; set; } = 1.0;

    public string Archetype =>
        IsMinion ? "Minion" :
        IsItemGranted && IsDoT ? "Item Skill (DoT)" :
        IsItemGranted ? "Item Skill" :
        IsAttack && IsMelee ? "Attack (Melee)" :
        IsAttack && IsProjectile ? "Attack (Proj)" :
        IsAttack ? "Attack" :
        IsSpell && IsDoT ? "Spell (DoT)" :
        IsSpell ? "Spell" : "Other";
}

/// <summary>
/// Support gem exported directly from PoB Community's live data.gems table.
/// </summary>
public sealed class SupportGemInfo
{
    public string GemId { get; set; } = "";
    public string Name { get; set; } = "";
    public string GrantedEffectId { get; set; } = "";
    public int Color { get; set; }
    public bool IsAwakened { get; set; }
    public bool IsExceptional { get; set; }
    public string? PlusVersionOf { get; set; }
    public List<string> Tags { get; set; } = new();
    public double ChaosPrice { get; set; } = 1.0;
    public bool HasLivePrice { get; set; }
}

/// <summary>
/// Unique item exported directly from PoB Community's live data.uniques tables.
/// RawText is the exact PoB item block passed straight into PoB's item constructor!
/// </summary>
public sealed class UniqueItemInfo
{
    public string Name { get; set; } = "";
    public string BaseType { get; set; } = "";
    public string ItemClass { get; set; } = "";
    public GearSlot Slot { get; set; }
    public bool IsTwoHanded { get; set; }
    public int ReqStr { get; set; }
    public int ReqDex { get; set; }
    public int ReqInt { get; set; }
    public string RawText { get; set; } = "";
    public List<string> ModLines { get; set; } = new();
    public List<string> SynergyTags { get; set; } = new();
    public double ChaosPrice { get; set; } = 10.0;
    public double SixLinkChaosPrice { get; set; } // Live 6L price from poe.ninja when available (0 if unlinked/N/A)
    public double DivinePrice { get; set; }
    public bool HasLivePrice { get; set; }
    public int ListingCount { get; set; }
    public double SparklineChangePct { get; set; }
}

public sealed class PoBCatalog
{
    public string PoBVersion { get; set; } = "";
    public DateTime LoadedAtUtc { get; set; } = DateTime.UtcNow;
    public List<ActiveSkillInfo> ActiveSkills { get; set; } = new();
    public List<SupportGemInfo> SupportGems { get; set; } = new();
    public List<string> AllGemNames { get; set; } = new();
    public List<UniqueItemInfo> Uniques { get; set; } = new();
}

public sealed class SecondarySkillGroupRequest
{
    public string SkillGemName { get; set; } = "";
    public string GrantedByUniqueName { get; set; } = "";
    public string GrantedSkillId { get; set; } = "";
    public int GrantedSkillLevel { get; set; }
    public List<string> SupportGemNames { get; set; } = new();
    public string Slot { get; set; } = "Helmet";
    public bool IncludeInFullDPS { get; set; } = true;
    public int SkillCount { get; set; } = 1;
}

public sealed class SkillDpsEntry
{
    public string Name { get; set; } = "";
    public double Dps { get; set; }
    public int Count { get; set; } = 1;
    public string Trigger { get; set; } = "";

    public string CompactLine =>
        $"{(Count > 1 ? $"{Count}× " : "")}{Name}{(!string.IsNullOrWhiteSpace(Trigger) && !Trigger.Equals(Name, StringComparison.OrdinalIgnoreCase) ? $" [{Trigger}]" : "")}: "
        + (Dps >= 1_000_000 ? $"{Dps / 1_000_000.0:0.##}M" : Dps >= 1_000 ? $"{Dps / 1_000.0:0.#}k" : $"{Dps:0}");
}

public sealed class SkillGroupSummary
{
    public string Role { get; set; } = "Main 6L";
    public string Slot { get; set; } = "Body Armour";
    public string ActiveSkill { get; set; } = "";
    public List<string> Supports { get; set; } = new();
    public string BuiltInNotes { get; set; } = "";
    public double PoBDps { get; set; }

    public string CompactSummary =>
        $"{Slot}: {ActiveSkill}" + (Supports.Count > 0 ? $" ({Supports.Count + 1}L)" : "");

    public string DetailedLine =>
        $"{Role} [{Slot}]: {ActiveSkill}"
        + (Supports.Count > 0 ? $" + {string.Join(" + ", Supports)}" : "")
        + (!string.IsNullOrWhiteSpace(BuiltInNotes) ? $"  [{BuiltInNotes}]" : "")
        + (PoBDps > 0 ? $"  →  {PoBDps:N0} DPS" : "");
}

public sealed class SolvedTreeSpec
{
    public int ClassId { get; set; }
    public string ClassName { get; set; } = "";
    public int AscendClassId { get; set; }
    public string AscendancyName { get; set; } = "";
    public List<int> NodeIds { get; set; } = new();
    public Dictionary<int, int> MasterySelections { get; set; } = new(); // MasteryNodeId -> EffectId
    public List<string> MasteryDescriptions { get; set; } = new();
    public int MainPointsUsed { get; set; }
    public List<string> AuraGemNames { get; set; } = new();
    public List<string> HighlightNotables { get; set; } = new();
    public List<string> AllocatedKeystones { get; set; } = new();
    public string DefenseProfile { get; set; } = "Armour"; // Armour, Evasion, ArmourES, EvasionES, CI_ES, Block
    public string ScalingAxis { get; set; } = "";          // "", Str, Dex, Int, Omni, Mana, EsToDmg, PowerCharge, ArmourStack
    public string AnointNotable { get; set; } = "";        // e.g. "Tribal Fury", "Charisma", "Whispers of Doom"
    public int TimelessSocketNodeId { get; set; } = 0;     // Allocated Jewel Socket node ID for Timeless Jewel
    public int TimelessKeystoneNodeId { get; set; } = 0;   // Conquered Keystone node ID inside Timeless Large radius (hot-path O(1) swap!)
    public string TimelessJewelName { get; set; } = "";    // e.g. "Glorious Vanity (Xibaqua → Divine Flesh)"
    public string TimelessJewelRaw { get; set; } = "";     // Exact PoB item block socketed into Jewel <nodeId>
    public Dictionary<int, string> SocketedJewels { get; set; } = new(); // Allocated Jewel Socket NodeId -> PoB rare/unique jewel raw text
    public Dictionary<string, List<string>> EldritchImplicitsBySlot { get; set; } = new(); // Rare armour slot -> [Exarch, Eater] Eldritch implicits
    public string EldritchSummary { get; set; } = "";
    public string WatchersEyeLabel { get; set; } = "";
    public double WatchersEyeChaosPrice { get; set; }
    public int AuraEnlightenLevel { get; set; } // 0 or 3 (strictly capped at Lv3 — never Enlighten 4!)
    public string FlaskUptimeNote { get; set; } = "";
    public List<string> ActiveFlasks { get; set; } = new();
    public List<string> GeneratedBuffFlags { get; set; } = new(); // Producer-gated PoB config buffs (e.g. PowerCharges, FrenzyCharges, Onslaught, Intimidated:Gloves, Unnerved:Gloves)
    public string TreeHash { get; set; } = "";

    public SolvedTreeSpec WithAuras(List<string> auras, string hashSuffix) => new()
    {
        ClassId = ClassId,
        ClassName = ClassName,
        AscendClassId = AscendClassId,
        AscendancyName = AscendancyName,
        NodeIds = NodeIds,
        MasterySelections = MasterySelections,
        MasteryDescriptions = MasteryDescriptions,
        MainPointsUsed = MainPointsUsed,
        AuraGemNames = auras,
        HighlightNotables = HighlightNotables,
        AllocatedKeystones = AllocatedKeystones,
        DefenseProfile = DefenseProfile,
        ScalingAxis = ScalingAxis,
        AnointNotable = AnointNotable,
        TimelessSocketNodeId = TimelessSocketNodeId,
        TimelessKeystoneNodeId = TimelessKeystoneNodeId,
        TimelessJewelName = TimelessJewelName,
        TimelessJewelRaw = TimelessJewelRaw,
        SocketedJewels = SocketedJewels,
        EldritchImplicitsBySlot = EldritchImplicitsBySlot,
        EldritchSummary = EldritchSummary,
        WatchersEyeLabel = WatchersEyeLabel,
        WatchersEyeChaosPrice = WatchersEyeChaosPrice,
        AuraEnlightenLevel = auras.Count >= 2 ? AuraEnlightenLevel : 0,
        FlaskUptimeNote = FlaskUptimeNote,
        ActiveFlasks = ActiveFlasks,
        GeneratedBuffFlags = GeneratedBuffFlags,
        TreeHash = TreeHash + hashSuffix
    };

    public string AscendancyLabel =>
        !string.IsNullOrWhiteSpace(AscendancyName) && !AscendancyName.Equals("None", StringComparison.OrdinalIgnoreCase)
            ? AscendancyName
            : ClassName;

    public string SummaryLine
    {
        get
        {
            var parts = new List<string> { $"{AscendancyLabel} ({MainPointsUsed} pts)" };
            if (DefenseProfile == "CI_ES") parts.Add("CI ES");
            else if (DefenseProfile == "EvasionES") parts.Add("Eva/ES");
            if (AllocatedKeystones.Count > 0)
                parts.Add(string.Join(", ", AllocatedKeystones.Take(2)));
            if (!string.IsNullOrWhiteSpace(TimelessJewelName))
                parts.Add(TimelessJewelName);
            if (!string.IsNullOrWhiteSpace(AnointNotable))
                parts.Add($"Anoint: {AnointNotable}");
            if (AuraGemNames.Count > 0)
                parts.Add(string.Join(", ", AuraGemNames));
            return string.Join(" • ", parts);
        }
    }

    public string DetailedTooltip =>
        $"{AscendancyLabel} ({ClassName}, {MainPointsUsed} passive pts + 8 ascendancy pts • {DefenseProfile})"
        + (AllocatedKeystones.Count > 0 ? $"\nKeystones: {string.Join(", ", AllocatedKeystones)}" : "")
        + (MasteryDescriptions.Count > 0 ? $"\nMasteries ({MasteryDescriptions.Count}): {string.Join("; ", MasteryDescriptions.Take(4))}" : "")
        + (SocketedJewels.Count > 0 ? $"\nSocketed Jewels: {SocketedJewels.Count}" : "")
        + (!string.IsNullOrWhiteSpace(WatchersEyeLabel) ? $"\n{WatchersEyeLabel}" : "")
        + (!string.IsNullOrWhiteSpace(EldritchSummary) ? $"\n{EldritchSummary}" : "")
        + (!string.IsNullOrWhiteSpace(TimelessJewelName) ? $"\nTimeless Jewel: {TimelessJewelName}" : "")
        + (!string.IsNullOrWhiteSpace(AnointNotable) ? $"\nAmulet Anoint: {AnointNotable}" : "")
        + (!string.IsNullOrWhiteSpace(ScalingAxis) ? $"\nScaling: {ScalingAxis}" : "")
        + (AuraGemNames.Count > 0 ? $"\nAuras: {string.Join(", ", AuraGemNames)}{(AuraEnlightenLevel > 0 ? $" + Enlighten Lv{AuraEnlightenLevel}" : "")}" : "")
        + (ActiveFlasks.Count > 0 ? $"\nFlasks/Tinctures: {string.Join(", ", ActiveFlasks)}" : "")
        + (!string.IsNullOrWhiteSpace(FlaskUptimeNote) ? $"\nUptime: {FlaskUptimeNote}" : "")
        + (GeneratedBuffFlags.Count > 0 ? $"\nVerified Buffs: {string.Join(", ", GeneratedBuffFlags)}" : "")
        + (HighlightNotables.Count > 0 ? $"\nKey Notables: {string.Join(", ", HighlightNotables)}" : "");
}

public sealed class PoBEvalRequest
{
    public string SkillGemName { get; set; } = "";
    public string GrantedByUniqueName { get; set; } = "";
    public string GrantedSkillId { get; set; } = "";
    public int GrantedSkillLevel { get; set; }
    public List<string> SupportGemNames { get; set; } = new();
    public string MainSkillSlot { get; set; } = "Body Armour";
    public List<SecondarySkillGroupRequest> SecondaryGroups { get; set; } = new();
    public bool UseFullDps { get; set; } = false;
    public int MainSkillStageCount { get; set; } = 0; // Optional PoB stage/blade count override (e.g. BBoU unloaded blades)
    public int MainSkillCount { get; set; } = 1;      // Optional active count (e.g. Totems / attached Brands)
    public int MainActiveSkillIndex { get; set; } = 1;
    public Dictionary<string, string> EquippedUniqueRawBySlot { get; set; } = new();
    public string WeaponBaseCategory { get; set; } = "Staff"; // fallback baseline rare weapon class
    public bool UseTwoHandBaseline { get; set; } = true;
    public string OffhandMode { get; set; } = ""; // "", "Shield", "DualWield", "Quiver", "None"
    public bool IncludeExportCode { get; set; } = false;
    public SolvedTreeSpec? SolvedTree { get; set; }
    public BaselineConfig Baseline { get; set; } = new();
}

/// <summary>
/// Direct 1-to-1 mirror of Path of Building Community's Configuration tab (Modules/ConfigOptions.lua).
/// Applied identically in both Generic Baseline mode and Imported Character mode.
/// </summary>
public sealed class PoBConfigState
{
    public string EnemyIsBoss { get; set; } = "Pinnacle"; // None, Boss, Pinnacle, Uber
    public bool UsePowerCharges { get; set; }
    public bool UseFrenzyCharges { get; set; }
    public bool UseEnduranceCharges { get; set; }
    public bool BuffOnslaught { get; set; }
    public bool BuffUnholyMight { get; set; }
    public bool BuffTailwind { get; set; }
    public bool ConditionFullLife { get; set; }
    public bool ConditionLowLife { get; set; }
    public bool ConditionLeeching { get; set; }
    public bool ConditionOnConsecratedGround { get; set; }
    public bool ConditionEnemyChilled { get; set; }
    public bool ConditionEnemyFrozen { get; set; }
    public bool ConditionEnemyShocked { get; set; }
    public int ShockEffectPct { get; set; } = 15;
    public bool ConditionEnemyIgnited { get; set; }
    public bool ConditionEnemyBleeding { get; set; }
    public bool ConditionEnemyPoisoned { get; set; }
    public bool ConditionEnemyIntimidated { get; set; }
    public bool ConditionEnemyUnnerved { get; set; }
    public bool ConditionEnemyCoveredInAsh { get; set; }
    public bool ConditionEnemyMaimed { get; set; }
    public int WitheredStacks { get; set; }
    public string CustomMods { get; set; } = "";

    public PoBConfigState Clone() => (PoBConfigState)MemberwiseClone();
}

public sealed class ImportedItemEntry
{
    public string Slot { get; set; } = "";
    public string Name { get; set; } = "";
    public string BaseType { get; set; } = "";
    public string Rarity { get; set; } = "";
}

public sealed class ImportedCharacterInfo
{
    public int ClassId { get; set; }
    public int AscendClassId { get; set; }
    public string ClassName { get; set; } = "";
    public string AscendancyName { get; set; } = "";
    public int Level { get; set; } = 90;
    public int AllocatedNodes { get; set; }
    public List<int> AllocatedNodeIds { get; set; } = new();
    public Dictionary<int, int> MasterySelections { get; set; } = new();
    public List<string> AllocatedKeystones { get; set; } = new();
    public string AnointNotable { get; set; } = "";
    public string MainSkillName { get; set; } = "";
    public string MainSkillSlot { get; set; } = "Body Armour";
    public List<string> MainSupportNames { get; set; } = new();
    public int MainSkillCount { get; set; } = 1;
    public int MainSkillStageCount { get; set; } = 0;
    public int MainActiveSkillIndex { get; set; } = 1;
    public string WeaponBaseCategory { get; set; } = "None";
    public bool UseTwoHandBaseline { get; set; }
    public List<ImportedItemEntry> EquippedItems { get; set; } = new();
    public List<string> ActiveAuras { get; set; } = new();
    public PoBConfigState Config { get; set; } = new();
    public string BuildHash { get; set; } = "";

    public string AscendancyOrClass =>
        !string.IsNullOrWhiteSpace(AscendancyName) && !AscendancyName.Equals("None", StringComparison.OrdinalIgnoreCase)
            ? AscendancyName
            : ClassName;

    public string SummaryBadge =>
        $"Lv{Level} {AscendancyOrClass} • {AllocatedNodes} pts";
}

public sealed class BaselineConfig
{
    public int CharacterLevel { get; set; } = 90;
    public int GemLevel { get; set; } = 20;
    public int GemQuality { get; set; } = 20;
    public int GearTier { get; set; } = 1; // 0=Starter(<=100c), 1=Map(<=600c), 2=MidEndgame(<=3000c), 3=HighEndgame(>3000c)
    public double BaselineIncDamagePct { get; set; } = 250.0;
    public double BaselineIncSpeedPct { get; set; } = 40.0;
    public double BaselineIncCritPct { get; set; } = 200.0;
    public double BaselineCritMultiPct { get; set; } = 100.0; // +100% on top of 150% base = 250%
    public double BaselineFlatLife { get; set; } = 250.0;
    public double BaselineIncLifePct { get; set; } = 130.0;
    public double BaselineAllResPct { get; set; } = 30.0; // tree/bandit res; baseline rares bring total to ~75% cap
    public bool IsBossConfig { get; set; } = true;        // Pinnacle / Guardian boss resists
    public string ImportedBuildHash { get; set; } = "";
    public PoBConfigState PoBConfig { get; set; } = new();

    public BaselineConfig CloneForTier(int gearTier, int gemLevel, int gemQuality, int? characterLevel = null) => new()
    {
        CharacterLevel = characterLevel ?? CharacterLevel,
        GemLevel = gemLevel,
        GemQuality = gemQuality,
        GearTier = gearTier,
        BaselineIncDamagePct = BaselineIncDamagePct,
        BaselineIncSpeedPct = BaselineIncSpeedPct,
        BaselineIncCritPct = BaselineIncCritPct,
        BaselineCritMultiPct = BaselineCritMultiPct,
        BaselineFlatLife = BaselineFlatLife,
        BaselineIncLifePct = BaselineIncLifePct,
        BaselineAllResPct = BaselineAllResPct,
        IsBossConfig = IsBossConfig,
        ImportedBuildHash = ImportedBuildHash,
        PoBConfig = PoBConfig.Clone()
    };
}

public sealed class PoBEvalResult
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public double CombinedDps { get; set; }
    public double TotalDps { get; set; }
    public double FullDps { get; set; }
    public double AverageDamage { get; set; }
    public double Speed { get; set; }
    public double CritChance { get; set; }
    public double CritMultiplier { get; set; }
    public double HitChance { get; set; }
    public double Life { get; set; }
    public double LifeUnreserved { get; set; }
    public double EnergyShield { get; set; }
    public double Ward { get; set; }
    public double FireResist { get; set; }
    public double ColdResist { get; set; }
    public double LightningResist { get; set; }
    public double ChaosResist { get; set; }
    public double EffectiveHealthPool { get; set; }
    public double PhysMaxHit { get; set; }
    public double EleMaxHit { get; set; }
    public double ChaosMaxHit { get; set; }
    public double SpellSuppressChance { get; set; }
    public double ManaCost { get; set; }
    public double LifeCost { get; set; }
    public double EsCost { get; set; }
    public double EsRecovery { get; set; }
    public double ManaUnreserved { get; set; }
    public double NetManaRegen { get; set; }
    public double ManaLeechGainRate { get; set; }
    public double LifeRegenRecovery { get; set; }
    public double NetLifeRegen { get; set; }
    public double LifeLeechGainRate { get; set; }
    public double NetEsRegen { get; set; }
    public double EsLeechGainRate { get; set; }
    public double EsRecharge { get; set; }
    public double BlockChance { get; set; }
    public double SpellBlockChance { get; set; }
    public double LifeOnBlock { get; set; }
    public double EsOnBlock { get; set; }
    public double LifeRecoup { get; set; }
    public double EsRecoup { get; set; }
    public double MovementSpeedMod { get; set; } = 1.0;
    public double ActiveBrandLimit { get; set; }
    public double BrandAttachmentRange { get; set; }
    public double Str { get; set; }
    public double Dex { get; set; }
    public double Int { get; set; }
    public double ReqStr { get; set; }
    public double ReqDex { get; set; }
    public double ReqInt { get; set; }
    // PoB Clear / Coverage / Trigger Telemetry
    public double AreaOfEffectRadius { get; set; } // Metres
    public double ProjectileCount { get; set; }
    public double ChainCount { get; set; }
    public double PierceCount { get; set; }
    public double ForkCount { get; set; }
    public double SplitCount { get; set; }
    public double StrikeTargets { get; set; }
    public double SkillCooldown { get; set; }
    public double TriggerRate { get; set; }
    public double GuardUptimePct { get; set; }
    // PoB Multi-Instance Limits & Minion Telemetry
    public double ActiveTotemLimit { get; set; }
    public double ActiveTrapLimit { get; set; }
    public double ActiveMineLimit { get; set; }
    public double ActiveMinionLimit { get; set; }
    public double MinionCombinedDps { get; set; }
    // PoB Immunity & Avoidance Telemetry (exact CalcDefence outputs)
    public double FreezeAvoidChance { get; set; }
    public double ShockAvoidChance { get; set; }
    public double IgniteAvoidChance { get; set; }
    public double ChillAvoidChance { get; set; }
    public double StunAvoidChance { get; set; }
    public bool CorruptedBloodImmune { get; set; }
    public double BleedAvoidChance { get; set; }
    public double PoisonAvoidChance { get; set; }
    public Dictionary<string, int> AuraGemLevels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> ValidSupportNames { get; set; } = new();
    public List<SkillDpsEntry> SkillDpsBreakdown { get; set; } = new();
    public string? PoBExportCode { get; set; }
}

public sealed class PriceEntry
{
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public string BaseType { get; set; } = "";
    public double ChaosValue { get; set; }
    public double SixLinkChaosValue { get; set; }
    public double DivineValue { get; set; }
    public int ListingCount { get; set; }
    public double SparklineChangePct { get; set; }
}

public sealed class EconomySnapshot
{
    public long Id { get; set; }
    public string League { get; set; } = "";
    public DateTime FetchedAtUtc { get; set; }
    public double DivineChaosRate { get; set; } = 150.0;
    public int TotalItems { get; set; }
    public Dictionary<string, PriceEntry> UniquePrices { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, PriceEntry> GemPrices { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class SnapshotSummary
{
    public long Id { get; set; }
    public string League { get; set; } = "";
    public DateTime FetchedAtUtc { get; set; }
    public double DivineChaosRate { get; set; }
    public int TotalItems { get; set; }
}

public sealed class BuildConstraints
{
    public double? MinDps { get; set; }
    public double? MinEhp { get; set; }
    public double? MinPhysMaxHit { get; set; }
    public double? MaxCostDivines { get; set; }
    public bool RequireFreezeImmune { get; set; }
    public bool RequireShockImmune { get; set; }
    public bool RequireIgniteImmune { get; set; }
    public bool RequireStunImmune { get; set; }
    public bool RequireCorruptedBloodImmune { get; set; }
    public bool RequireBleedImmune { get; set; }
    public bool RequirePoisonImmune { get; set; }
    public bool RequireSpellSuppressCap { get; set; }
    public bool RequireCappedRes { get; set; }
    public bool RequireChaosResPositive { get; set; }
    public bool ApplyToNextDraft { get; set; } = true;

    public bool RequireFullEleAilmentImmune =>
        RequireFreezeImmune && RequireShockImmune && RequireIgniteImmune;

    public bool HasAnyEleAilmentConstraint =>
        RequireFreezeImmune || RequireShockImmune || RequireIgniteImmune;

    public bool HasAnyImmunityConstraint =>
        HasAnyEleAilmentConstraint || RequireStunImmune || RequireCorruptedBloodImmune
        || RequireBleedImmune || RequirePoisonImmune;

    public bool HasAny =>
        MinDps.HasValue || MinEhp.HasValue || MinPhysMaxHit.HasValue || MaxCostDivines.HasValue
        || HasAnyImmunityConstraint || RequireSpellSuppressCap || RequireCappedRes || RequireChaosResPositive;

    public string Signature =>
        $"{(RequireFreezeImmune ? 1 : 0)}{(RequireShockImmune ? 1 : 0)}{(RequireIgniteImmune ? 1 : 0)}{(RequireStunImmune ? 1 : 0)}{(RequireCorruptedBloodImmune ? 1 : 0)}{(RequireBleedImmune ? 1 : 0)}{(RequirePoisonImmune ? 1 : 0)}{(RequireSpellSuppressCap ? 1 : 0)}{(RequireCappedRes ? 1 : 0)}{(RequireChaosResPositive ? 1 : 0)}|{MinDps?.ToString("0") ?? ""}|{MinEhp?.ToString("0") ?? ""}|{MinPhysMaxHit?.ToString("0") ?? ""}";

    public BuildConstraints Clone() => (BuildConstraints)MemberwiseClone();

    public bool Matches(EvaluatedBuild b)
    {
        if (MinDps.HasValue && b.PoBDps < MinDps.Value) return false;
        if (MinEhp.HasValue && b.EffectiveHealthPool < MinEhp.Value) return false;
        if (MinPhysMaxHit.HasValue && b.PhysMaxHit < MinPhysMaxHit.Value) return false;
        if (MaxCostDivines.HasValue && b.TotalCostDivines > MaxCostDivines.Value) return false;
        if (RequireFreezeImmune && !b.IsFreezeImmune) return false;
        if (RequireShockImmune && !b.IsShockImmune) return false;
        if (RequireIgniteImmune && !b.IsIgniteImmune) return false;
        if (RequireStunImmune && !b.IsStunImmune) return false;
        if (RequireCorruptedBloodImmune && !b.CorruptedBloodImmune) return false;
        if (RequireBleedImmune && !b.IsBleedImmune) return false;
        if (RequirePoisonImmune && !b.IsPoisonImmune) return false;
        if (RequireSpellSuppressCap && b.SpellSuppressChance < 99.5) return false;
        if (RequireCappedRes && b.MinEleRes < 74.5) return false;
        if (RequireChaosResPositive && b.ChaosResist < 0.0 && !(b.Life <= 1.5 && b.EnergyShield >= 500)) return false;
        return true;
    }

    /// <summary>
    /// Augmented Lagrangian feasibility multiplier in (0, 1] for PoB-verified builds:
    /// returns 1.0 when all active constraints are satisfied, and smoothly penalizes residual
    /// cap deficits d_c = max(0, tau_c - v_c) so feasible builds strictly dominate infeasible ones.
    /// </summary>
    public double ComputeFeasibilityMultiplier(PoBEvalResult ev)
    {
        if (!HasAny || !ApplyToNextDraft) return 1.0;
        double mult = 1.0;
        if (RequireFreezeImmune && ev.FreezeAvoidChance < 99.5)
            mult *= Math.Clamp(0.28 + 0.50 * (ev.FreezeAvoidChance / 100.0), 0.28, 0.78);
        if (RequireShockImmune && ev.ShockAvoidChance < 99.5)
            mult *= Math.Clamp(0.28 + 0.50 * (ev.ShockAvoidChance / 100.0), 0.28, 0.78);
        if (RequireIgniteImmune && ev.IgniteAvoidChance < 99.5)
            mult *= Math.Clamp(0.28 + 0.50 * (ev.IgniteAvoidChance / 100.0), 0.28, 0.78);
        if (RequireStunImmune && ev.StunAvoidChance < 99.5)
            mult *= Math.Clamp(0.30 + 0.48 * (ev.StunAvoidChance / 100.0), 0.30, 0.78);
        if (RequireCorruptedBloodImmune && !ev.CorruptedBloodImmune)
            mult *= 0.45;
        if (RequireBleedImmune && ev.BleedAvoidChance < 99.5)
            mult *= Math.Clamp(0.35 + 0.45 * (ev.BleedAvoidChance / 100.0), 0.35, 0.80);
        if (RequirePoisonImmune && ev.PoisonAvoidChance < 99.5)
            mult *= Math.Clamp(0.35 + 0.45 * (ev.PoisonAvoidChance / 100.0), 0.35, 0.80);
        if (RequireSpellSuppressCap && ev.SpellSuppressChance < 99.5)
            mult *= Math.Clamp(0.35 + 0.50 * (ev.SpellSuppressChance / 100.0), 0.35, 0.85);
        if (RequireCappedRes)
        {
            double minRes = Math.Min(ev.FireResist, Math.Min(ev.ColdResist, ev.LightningResist));
            if (minRes < 74.5) mult *= Math.Clamp(0.40 + 0.45 * Math.Max(0, minRes / 75.0), 0.40, 0.85);
        }
        if (RequireChaosResPositive && ev.ChaosResist < 0.0 && !(ev.Life <= 1.5 && ev.EnergyShield >= 500))
            mult *= 0.55;
        if (MinPhysMaxHit.HasValue && ev.PhysMaxHit < MinPhysMaxHit.Value)
            mult *= Math.Clamp(0.30 + 0.60 * (ev.PhysMaxHit / Math.Max(1.0, MinPhysMaxHit.Value)), 0.30, 0.90);
        if (MinEhp.HasValue && ev.EffectiveHealthPool < MinEhp.Value)
            mult *= Math.Clamp(0.30 + 0.60 * (ev.EffectiveHealthPool / Math.Max(1.0, MinEhp.Value)), 0.30, 0.90);
        return mult;
    }
}

public sealed class OptimizerSettings
{
    public BaselineConfig Baseline { get; set; } = new();
    public bool UseMaxBudget { get; set; } = false;       // Default OFF (unbounded natural optimal cost)
    public double MaxBudgetChaos { get; set; } = 1500.0;  // Used only when UseMaxBudget is true
    public double[] BudgetTiersChaos { get; set; } = [50, 300, 1500, 7500];
    public int MaxUniqueSlots { get; set; } = 4;
    public int MaxSupports { get; set; } = 5;
    public bool EnableFactorGraphCombos { get; set; } = true;
    public double RareSlotOpportunityTaxPct { get; set; } = 5.0; // % effective DPS penalty per unique beyond 2 if resists aren't capped
    public double UncappedResistTaxPerPct { get; set; } = 0.25;  // % effective DPS penalty per missing % ele res below 75
    public int MaxSkillsToEvaluate { get; set; } = 400;
    public int TopUniquesPerSlot { get; set; } = 12;
    public int WorkerCount { get; set; } = Math.Clamp(Environment.ProcessorCount - 1, 2, 12);
    public bool ExcludeAwakenedGems { get; set; } = false;
    public bool ExcludeExceptionalGems { get; set; } = true;
    public bool RequireLivePrices { get; set; } = true;
    public bool HideScarceItems { get; set; } = true;
    public bool AutoSolvePassiveTree { get; set; } = true;
    public bool BuildAccuracy { get; set; } = true;
    public bool BuildClear { get; set; } = true;
    public bool BuildEhp { get; set; } = true;
    public bool OneButtonOnly { get; set; } = false;
    public int MinListingCount { get; set; } = 15;
    public double MinPhysMaxHit { get; set; } = 5000.0;
    public double MinEleMaxHit { get; set; } = 14000.0;
    public string SkillFilter { get; set; } = ""; // optional substring filter (e.g. "Cyclone" or empty for all)
    public string ArchetypeFilter { get; set; } = "All"; // All, Attack (Melee), Attack (Proj), Spell
    public ArchetypeSeed? ActiveArchetypeSeed { get; set; } // Optional guided archetype constraints from Archetype Finder
    public bool HasImportedCharacter { get; set; }
    public bool ImportedKeepGearOnly { get; set; } = true;
    public string ImportedWeaponCategory { get; set; } = "None";
    public bool ImportedUseTwoHand { get; set; }
    public bool IncludeMinionSkills { get; set; } = true;
    public BuildConstraints Constraints { get; set; } = new();
}

public sealed class SlotChoice
{
    public string Slot { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = ""; // Active, Support, Unique, Baseline Rare
    public double ChaosPrice { get; set; }
    public double DivinePrice { get; set; }
    public double MarginalDpsGainPct { get; set; }
    public double MarginalEhpGainPct { get; set; }
    public int ListingCount { get; set; }
    public string Notes { get; set; } = "";

    public string CostCompact =>
        ChaosPrice < 0.5 ? "—" :
        DivinePrice >= 1.0 ? $"{DivinePrice:0.#}d" :
        ChaosPrice >= 1000.0 ? $"{ChaosPrice / 1000.0:0.#}k c" :
        $"{ChaosPrice:0.#}c";

    public string CostTooltip =>
        ChaosPrice < 0.5 ? "Included / baseline slot (0c)" :
        DivinePrice >= 0.1 ? $"{ChaosPrice:N0}c ({DivinePrice:0.##} Div)" :
        $"{ChaosPrice:N0}c";

    public string MarginalDpsDisplay =>
        Math.Abs(MarginalDpsGainPct) < 0.05 ? "—" : $"{MarginalDpsGainPct:+0.0;-0.0;0}%";
    public string MarginalEhpDisplay =>
        Math.Abs(MarginalEhpGainPct) < 0.05 ? "—" : $"{MarginalEhpGainPct:+0.0;-0.0;0}%";
    public string ListingsDisplay =>
        ListingCount > 0 ? ListingCount.ToString() : "—";
}

public sealed class EvaluatedBuild
{
    public string Id { get; set; } = "";
    public string SkillName { get; set; } = "";
    public string Archetype { get; set; } = "";
    public string BudgetTierLabel { get; set; } = "";
    public double BudgetCeilingChaos { get; set; }
    public double TotalCostChaos { get; set; }
    public double TotalCostDivines { get; set; }
    public int UniqueSlotsUsed { get; set; }
    public int TotalSlotsUsed { get; set; } // 1 active + N supports + M unique slots
    public double PoBDps { get; set; }
    public double EffectiveDps { get; set; } // PoBDps after slot/resist opportunity-cost adjustment
    public double DpsPerSlot => TotalSlotsUsed > 0 ? EffectiveDps / TotalSlotsUsed : 0;
    public double DpsPerChaos => EffectiveDps / Math.Max(10.0, TotalCostChaos);
    public double ScalingElasticity { get; set; } // Smoothed log-log slope d(log DPS)/d(log Cost), clamped [0, 0.85]
    public double ScalingMultPer10x { get; set; } = 1.0; // 10^E: DPS multiplier per 10x currency invested (e.g. 2.1x)
    public double ScalingEfficiency
    {
        get
        {
            double costOrder = Math.Log10(Math.Max(10.0, TotalCostChaos));
            double viableWeight = EffectiveDps >= 25_000 ? 1.0 : Math.Clamp(EffectiveDps / 25_000.0, 0.0, 1.0);
            return Math.Round((ScalingMultPer10x / Math.Max(1.0, costOrder)) * viableWeight, 2);
        }
    }
    public double SlotElasticity { get; set; }    // d(log DPS) / d(Slots)
    public bool IsParetoOptimal { get; set; }     // 2D Pareto frontier over (Low Cost, High Scaling Speed)
    public int GearTier { get; set; } = 1;
    public int CharacterLevel { get; set; } = 90;
    public int MainGemLevel { get; set; } = 20;
    public int MainGemQuality { get; set; } = 20;
    public double Life { get; set; }
    public double EnergyShield { get; set; }
    public double Ward { get; set; }
    public double EffectiveHealthPool { get; set; }
    public double PhysMaxHit { get; set; }
    public double EleMaxHit { get; set; }
    public double ChaosMaxHit { get; set; }
    public double MinMaxHit { get; set; }
    public double SurvivabilityScore { get; set; }
    public double HitChance { get; set; } = 100.0;
    public double ManaCost { get; set; }
    public double ManaUnreserved { get; set; }
    public double LifeCost { get; set; }
    public double EsCost { get; set; }
    public double SustainUptimePct { get; set; } = 100.0;
    public double EhpRecoveryPctPerSec { get; set; }
    public double MovementSpeedPct { get; set; }
    public double BlockChance { get; set; }
    public double SpellBlockChance { get; set; }
    public string WeaponTopologyLabel { get; set; } = "";
    public bool IsOneButton { get; set; } = true;
    public bool IsFeasible { get; set; } = true;
    public string FeasibilityWarnings { get; set; } = "";
    public double MinEleRes { get; set; }
    public double ChaosResist { get; set; }
    public double SpellSuppressChance { get; set; }
    public double FreezeAvoidChance { get; set; }
    public double ShockAvoidChance { get; set; }
    public double IgniteAvoidChance { get; set; }
    public double StunAvoidChance { get; set; }
    public bool CorruptedBloodImmune { get; set; }
    public double BleedAvoidChance { get; set; }
    public double PoisonAvoidChance { get; set; }
    public bool IsMinionBuild { get; set; }

    public bool IsFreezeImmune => FreezeAvoidChance >= 99.5;
    public bool IsShockImmune => ShockAvoidChance >= 99.5;
    public bool IsIgniteImmune => IgniteAvoidChance >= 99.5;
    public bool IsFullEleAilmentImmune => IsFreezeImmune && IsShockImmune && IsIgniteImmune;
    public bool IsStunImmune => StunAvoidChance >= 99.5;
    public bool IsBleedImmune => BleedAvoidChance >= 99.5;
    public bool IsPoisonImmune => PoisonAvoidChance >= 99.5;

    public string ImmunitiesCompact
    {
        get
        {
            var tags = new List<string>(4);
            if (IsFullEleAilmentImmune) tags.Add("ELE");
            else
            {
                if (IsFreezeImmune) tags.Add("FRZ");
                if (IsShockImmune) tags.Add("SHK");
                if (IsIgniteImmune) tags.Add("IGN");
            }
            if (IsStunImmune) tags.Add("STN");
            if (CorruptedBloodImmune) tags.Add("CB");
            if (IsBleedImmune && tags.Count < 4) tags.Add("BLD");
            if (IsPoisonImmune && tags.Count < 4) tags.Add("PSN");
            return tags.Count > 0 ? string.Join(" · ", tags) : "—";
        }
    }

    public string ImmunitiesTooltip =>
        $"Elemental Ailments: Freeze {FreezeAvoidChance:0}% · Shock {ShockAvoidChance:0}% · Ignite {IgniteAvoidChance:0}%"
        + $"\nStun Avoid: {StunAvoidChance:0}%  |  Corrupted Blood: {(CorruptedBloodImmune ? "Immune ✓" : "No")}"
        + $"\nBleed Avoid: {BleedAvoidChance:0}%  |  Poison Avoid: {PoisonAvoidChance:0}%"
        + $"\nSpell Suppress: {SpellSuppressChance:0}%  |  Chaos Res: {(Life <= 1.5 && EnergyShield >= 500 ? "Immune (CI)" : $"{ChaosResist:0}%")}";

    public int WarningCount =>
        string.IsNullOrWhiteSpace(FeasibilityWarnings)
            ? 0
            : FeasibilityWarnings.Split('•', StringSplitOptions.RemoveEmptyEntries).Length;

    public string HealthBadge =>
        WarningCount == 0 ? "✓" : $"⚠ {WarningCount}";

    public double CritChance { get; set; }
    public double CritMultiplier { get; set; }
    public double Speed { get; set; }
    public double AreaOfEffectRadius { get; set; }
    public double ProjectileCount { get; set; }
    public double ChainCount { get; set; }

    // Multi-Factor Screen Clear & Ease-of-Use (0..100) + Factor Graph Combo Metadata
    public double ClearScore { get; set; } = 50.0;
    public double EaseScore { get; set; } = 65.0;
    public string ClearBreakdown { get; set; } = "";
    public string EaseBreakdown { get; set; } = "";
    public string ComboLabel { get; set; } = "";
    public int MainSkillStageCount { get; set; } = 0;
    public int MainSkillCount { get; set; } = 1;
    public int MainActiveSkillIndex { get; set; } = 1;

    /// <summary>
    /// All-Rounder Cobb-Douglas utility score (DPS^0.55 * Clear^0.30 * Ease^0.15, normalized to DPS scale):
    /// rewards high real DPS only when backed by genuine map clear coverage and comfortable playstyle.
    /// </summary>
    public double AllRounderScore
    {
        get
        {
            if (EffectiveDps <= 0) return 0;
            double clearNorm = Math.Clamp(ClearScore, 10.0, 100.0) / 55.0;
            double easeNorm = Math.Clamp(EaseScore, 10.0, 100.0) / 65.0;
            return EffectiveDps * Math.Pow(clearNorm, 0.72) * Math.Pow(easeNorm, 0.45);
        }
    }

    /// <summary>
    /// Chill Mapper utility score (heavy weight on Screen Clear & Ease-of-Use with viable map DPS floor).
    /// </summary>
    public double MapperScore
    {
        get
        {
            if (EffectiveDps <= 0) return 0;
            double dpsGate = Math.Clamp(Math.Log10(Math.Max(10_000.0, EffectiveDps)) / 6.0, 0.35, 1.15);
            return Math.Round((ClearScore * 0.58 + EaseScore * 0.42) * dpsGate, 1);
        }
    }

    public string SkillDisplayName =>
        string.IsNullOrWhiteSpace(ComboLabel) ? SkillName : $"{SkillName} ({ComboLabel})";
    public string SkillTooltip =>
        $"{SkillDisplayName} — {Archetype} ({BudgetTierLabel})"
        + $"\nPoB Full DPS: {PoBDps:N0}  |  Adjusted DPS: {EffectiveDps:N0}"
        + $"\nClear: {ClearScore:0}/100 ({ClearBreakdown})"
        + $"\nEase: {EaseScore:0}/100 ({EaseBreakdown})";
    public string CostCompact =>
        TotalCostDivines >= 1.0 ? $"{TotalCostDivines:0.#}d" : $"{TotalCostChaos:0}c";
    public string CostTooltip =>
        $"{TotalCostChaos:N0}c ({TotalCostDivines:0.##} Div) • {BudgetTierLabel} • {UniqueSlotsUsed} uniques / {TotalSlotsUsed} total slots";
    public string DpsCompact =>
        PoBDps >= 1_000_000 ? $"{PoBDps / 1_000_000.0:0.##}M" :
        PoBDps >= 1_000 ? $"{PoBDps / 1_000.0:0.#}k" : $"{PoBDps:0}";
    public List<SkillDpsEntry> SkillDpsBreakdown { get; set; } = new();

    public bool HasMultiSkillBreakdown => SkillDpsBreakdown.Count > 1;

    public string FullDpsBreakdownCompact =>
        SkillDpsBreakdown.Count > 1
            ? string.Join(" + ", SkillDpsBreakdown.OrderByDescending(x => x.Dps).Select(x => x.CompactLine))
            : (SkillDpsBreakdown.Count == 1 ? SkillDpsBreakdown[0].CompactLine : DpsCompact);

    public string DpsTooltip
    {
        get
        {
            string baseLine = $"PoB Full DPS: {PoBDps:N0}\nAdjusted DPS: {EffectiveDps:N0}\nDPS/Chaos: {DpsPerChaos:N0}  |  Scaling: {ScalingMultPer10x:0.00}x per 10x cost (Eff {ScalingEfficiency:0.00})";
            if (SkillDpsBreakdown.Count == 0) return baseLine;
            double sum = Math.Max(1.0, SkillDpsBreakdown.Sum(x => x.Dps));
            var lines = SkillDpsBreakdown
                .OrderByDescending(x => x.Dps)
                .Select(x => $"  • {x.CompactLine} ({x.Dps / sum * 100.0:0}%)");
            return baseLine + "\nFullDPS Breakdown:\n" + string.Join("\n", lines);
        }
    }
    public string EhpCompact => EffectiveHealthPool >= 1000 ? $"{EffectiveHealthPool / 1000.0:0.#}k" : $"{EffectiveHealthPool:0}";
    public string EhpTooltip =>
        $"PoB EHP: {EffectiveHealthPool:N0}  |  Survivability: {SurvivabilityScore:F2}x"
        + (!string.IsNullOrWhiteSpace(WeaponTopologyLabel) ? $"  •  {WeaponTopologyLabel}" : "")
        + $"\nLife: {Life:N0}  |  ES: {EnergyShield:N0}{(Ward > 0.5 ? $"  |  Ward: {Ward:N0}" : "")}"
        + $"\nMax Hits — Phys: {PhysMaxHit:N0}  |  Ele: {EleMaxHit:N0}  |  Chaos: {(Life <= 1.5 && EnergyShield >= 500 ? "Immune (CI)" : $"{ChaosMaxHit:N0}")}"
        + $"\neHP Recovery: {EhpRecoveryPctPerSec:F1}%/s  |  Block: {BlockChance:0}%/{SpellBlockChance:0}%"
        + $"\nLowest Ele Res: {MinEleRes:0}%";
    public string MaxHitCompact => $"{PhysMaxHit / 1000.0:0.#}k / {EleMaxHit / 1000.0:0.#}k";
    public string ClearDisplay => $"{ClearScore:0}";
    public string ClearTooltip
    {
        get
        {
            double screens = Math.Round(ClearScore / 100.0 * 1.5, 2);
            string capTag = ClearScore >= 99.5 ? " • PoE Cap" : "";
            string msTag = MovementSpeedPct != 0 ? $" • {MovementSpeedPct:+0;-0;0}% MS" : "";
            return $"Screen Clear: {ClearScore:0}/100 ({screens:0.##} screens{capTag}{msTag})\n{ClearBreakdown}";
        }
    }
    public string EaseDisplay => $"{EaseScore:0} ({PlaystyleBadge})";
    public string EaseTooltip => $"Ease-of-Use Score: {EaseScore:0}/100 ({PlaystyleBadge})\n{EaseBreakdown}";
    public string PlaystyleBadge => EaseScore >= 88 && IsOneButton ? "Auto" : (IsOneButton ? "1-Btn" : "2-Btn");
    public string StatusBadge => string.IsNullOrWhiteSpace(FeasibilityWarnings) ? $"OK ({SustainUptimePct:0}%)" : FeasibilityWarnings;
    public string StatusTooltip => string.IsNullOrWhiteSpace(FeasibilityWarnings)
        ? $"Feasible build • {SustainUptimePct:0}% cost sustain • {EhpRecoveryPctPerSec:F1}%/s eHP recovery • {ManaUnreserved:0} unreserved mana"
            + (!string.IsNullOrWhiteSpace(SolvedTree?.FlaskUptimeNote) ? $"\nFlasks: {SolvedTree.FlaskUptimeNote}" : "")
        : $"Warnings: {FeasibilityWarnings}\nCost Sustain: {SustainUptimePct:0}% • eHP Recovery: {EhpRecoveryPctPerSec:F1}%/s • Unreserved Mana: {ManaUnreserved:0}"
            + (!string.IsNullOrWhiteSpace(SolvedTree?.FlaskUptimeNote) ? $"\nFlasks: {SolvedTree.FlaskUptimeNote}" : "");
    public string ClearEaseCompact => $"{ClearScore:0} / {EaseScore:0}";
    public string SupportsSummary { get; set; } = "";
    public string UniquesSummary { get; set; } = "";
    public string MainSkillSlot { get; set; } = "Body Armour";
    public List<SkillGroupSummary> SkillGroups { get; set; } = new();
    public string LinksDisplay =>
        SkillGroups.Count > 1
            ? string.Join("  |  ", SkillGroups.Select(g => g.CompactSummary))
            : (SkillGroups.Count == 1
                ? $"[{SkillGroups[0].Slot}] {SupportsSummary}"
                : SupportsSummary);
    public string LinksTooltip =>
        SkillGroups.Count > 0
            ? string.Join("\n", SkillGroups.Select(g => g.DetailedLine))
            : $"Main [{MainSkillSlot}]: {SkillName} + {SupportsSummary}";
    public string? PoBExportCode { get; set; }
    public SolvedTreeSpec? SolvedTree { get; set; }
    public string AscendancyDisplay => SolvedTree is not null ? SolvedTree.AscendancyLabel : "Generic";
    public string TreeSummaryLine => SolvedTree is not null ? SolvedTree.SummaryLine : "Generic Lv90 Baseline";
    public string TreeTooltip => SolvedTree is not null ? SolvedTree.DetailedTooltip : "Generic Lv90 stat baseline (or imported character tree)";
    public List<SlotChoice> Slots { get; set; } = new();
    public Dictionary<string, string> EquippedUniqueRawBySlot { get; set; } = new();
    public List<string> SupportGemNames { get; set; } = new();
    public List<SecondarySkillGroupRequest> SecondaryGroups { get; set; } = new();
    public string WeaponBaseCategory { get; set; } = "Staff";
    public bool UseTwoHandBaseline { get; set; } = true;
    public string OffhandMode { get; set; } = "";
    public string GrantedByUniqueName { get; set; } = "";
    public string GrantedSkillId { get; set; } = "";
    public int GrantedSkillLevel { get; set; }
}
