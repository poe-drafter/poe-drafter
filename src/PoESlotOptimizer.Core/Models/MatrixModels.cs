using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace PoESlotOptimizer.Core.Models;

[Flags]
public enum FeatureFlags : uint
{
    None             = 0,
    NoElemental      = 1u << 0, // Brutality / Void Manipulation
    NoNonFire        = 1u << 1, // Avatar of Fire
    NoCrit           = 1u << 2, // Resolute Technique / Elemental Overload
    NoEleAilments    = 1u << 3, // Elemental Focus (prevents Ignite/Shock/Chill)
    NoChaos          = 1u << 4, // Brutality
    EleCanPoison     = 1u << 5, // Volkuur's / Pneumatic
    AllDmgCanIgnite  = 1u << 6, // Shaper of Flames / Stormfire
    IsSpellEcho        = 1u << 7,
    IsMultistrike      = 1u << 8,
    GlassCannon        = 1u << 9,  // +Physical/Damage Taken downside (e.g. Abyssus)
    Battlemage         = 1u << 10, // Main Hand weapon flat damage added to Spells (Wing of the Wyvern, Cadigan's, Martyr)
    SpellDmgToAttacks  = 1u << 11, // Crown of Eyes / Battlemage's Cry
    Spellblade         = 1u << 12, // Spellblade Support: 135% 1H melee weapon flat damage added to Spells
    OneHandMeleeWeapon = 1u << 13, // Equipped Weapon 1 is a 1H melee weapon (eligible for Spellblade)
    InvertEleRes       = 1u << 14, // Rakiata's Dance / Elemental Mastery (treats enemy ele res as inverted!)
    ReturningProj      = 1u << 15, // Nimis / Returning Projectiles Support (returning proj second hit)
    AllEleToChaos      = 1u << 16, // Original Sin (100% Ele converted to Chaos)
    ChaosResZero       = 1u << 17, // Original Sin (Nearby Enemies' Chaos Resistance is 0)
    GrantsElusive      = 1u << 18, // Nightblade / Assassin Elusive producer
    NoPhysical         = 1u << 19, // DealNoPhysical (Avatar of Fire, Doryani's Prototype, Dyadian Dawn)
    NoFire             = 1u << 20, // DealNoFire
    NoCold             = 1u << 21, // DealNoCold
    NoLightning        = 1u << 22, // DealNoLightning
    CannotBeEvaded     = 1u << 23, // Lioneye's Glare, Lycosidae, Resolute Technique (100% hit!)
    CanExplode         = 1u << 24, // Profane Bloom, Inpulsa's, Gratuitous Violence, Hinekora
    TransfigOfMind     = 1u << 25, // Hierophant Divine Guidance / Crown of the Inward Eye
}

/// <summary>
/// Producer-gated PoB Condition / ActorCondition / EnemyCondition tokens.
/// A conditional mod activates in Stage-1 ONLY when the build has a verified producer for its required bits.
/// </summary>
[Flags]
public enum ConditionTokens : uint
{
    None            = 0,
    HasCold         = 1u << 0,  // Enemy Chilled / Frozen (Cold hit > 0 or Cold tag)
    HasLightning    = 1u << 1,  // Enemy Shocked (Lightning hit > 0 or Lightning tag)
    HasFire         = 1u << 2,  // Enemy Ignited / Burning / Fire damage
    HasPhys         = 1u << 3,  // Physical hit > 0
    HasChaos        = 1u << 4,  // Chaos hit > 0
    IsCrit          = 1u << 5,  // Non-DoT, non-NoCrit build (CriticalStrike / CritRecently)
    IsLeeching      = 1u << 6,  // Hit-based build (Leeching / FullLife / FullEnergyShield / HitRecently)
    IsCursed        = 1u << 7,  // Build has an active Curse / Mark / Blasphemy (Law 3 orthogonal layer!)
    HasPowerChg     = 1u << 8,  // Power Charges generated
    HasFrenzyChg    = 1u << 9,  // Frenzy Charges generated
    HasEndurChg     = 1u << 10, // Endurance Charges generated
    HasElusive      = 1u << 11, // Nightblade / Assassin Elusive
    IsMultiEle      = 1u << 12, // 2+ elemental channels (Trinity Resonance!)
    IsDualWield     = 1u << 13, // Dual Wielding
    IsShield        = 1u << 14, // Using Shield
    IsCI            = 1u << 15, // Chaos Inoculation (always FullLife!)
    IsLowLife       = 1u << 16, // Low Life / Pain Attunement
    UsingStaff      = 1u << 17, // Using Staff / Warstaff (47x tree & unique crit/block/dmg mods!)
    UsingWand       = 1u << 18, // Using Wand
    IsMarked        = 1u << 19, // Marked enemy (Attack Mark on Hit / Sniper's / Assassin's Mark)
    HasHerald       = 1u << 20, // AffectedByHerald
    HasArcaneSurge  = 1u << 21, // AffectedByArcaneSurge (Arcane Surge / Hierophant)
    IsChannelling   = 1u << 22, // Channelling skill tag
    UsingFlask      = 1u << 23, // Active utility/life flask
    BlockedRecently = 1u << 24, // Shield / Staff / Dual Wield block-capable character (Gladiator More Than Skill!)
    EnemyBleeding   = 1u << 25, // Enemy Bleeding (Phys attack / Bleed chance)
    EnemyPoisoned   = 1u << 26, // Enemy Poisoned (Chaos / Poison chance)
    HasLifetap      = 1u << 27, // Lifetap active
}

/// <summary>
/// Stat vector S(x) for evaluating PoB PerStat / Multiplier bilinear coupling deltas S(x)^T * B * x.
/// </summary>
public readonly record struct BilinearStatProfile(
    float Str,
    float Dex,
    float Int,
    float Omni,
    float EnergyShield,
    float Armour,
    float Evasion,
    float Mana,
    float Life,
    float Accuracy,
    float PowerCharges,
    float FrenzyCharges,
    float EnduranceCharges,
    float AilmentsOnEnemy,
    float Rage,
    float Level,
    float Resonance,
    float ElusiveEffect,
    float BlockChance = 0f,
    float AllocatedMasteries = 5f,
    float TotemsSummoned = 0f,
    float InspirationCharges = 5f,
    float Intensity = 3f,
    float TraumaStacks = 10f,
    float Fortification = 20f,
    float Cruelty = 30f,
    float ActiveHeralds = 1f)
{
    public float GetAxisValue(string? axis) => axis switch
    {
        "Str" => Str,
        "Dex" => Dex,
        "Int" => Int,
        "Omni" => Omni,
        "AllAttr" => Str + Dex + Int,
        "EnergyShield" => EnergyShield,
        "Armour" => Armour,
        "Evasion" => Evasion,
        "Mana" => Mana,
        "Life" => Life,
        "Accuracy" => Accuracy,
        "PowerCharge" => PowerCharges,
        "FrenzyCharge" => FrenzyCharges,
        "EnduranceCharge" => EnduranceCharges,
        "AilmentOnEnemy" => AilmentsOnEnemy,
        "Rage" => Rage,
        "Level" => Level,
        "Resonance" => Resonance,
        "ElusiveEffect" => ElusiveEffect,
        "BlockChance" => BlockChance,
        "AllocatedMasteries" => AllocatedMasteries,
        "TotemsSummoned" => TotemsSummoned,
        "InspirationCharge" => InspirationCharges,
        "Intensity" => Intensity,
        "TraumaStacks" => TraumaStacks,
        "Fortification" => Fortification,
        "Cruelty" => Cruelty,
        "Herald" => ActiveHeralds,
        _ => 0f
    };

    public static ConditionTokens BuildDefaultConditions(SkillBaseProfile skill, bool isCi = false, bool isDualWield = false, bool hasCurseOrMark = true)
    {
        var c = ConditionTokens.None;
        bool hasCold = skill.BaseColdHit > 0f || skill.GemTags.Any(t => t.Equals("cold", StringComparison.OrdinalIgnoreCase));
        bool hasLight = skill.BaseLightHit > 0f || skill.GemTags.Any(t => t.Equals("lightning", StringComparison.OrdinalIgnoreCase));
        bool hasFire = skill.BaseFireHit > 0f || skill.GemTags.Any(t => t.Equals("fire", StringComparison.OrdinalIgnoreCase));
        bool hasPhys = skill.BasePhysHit > 0f || skill.GemTags.Any(t => t.Equals("physical", StringComparison.OrdinalIgnoreCase));
        bool hasChaos = skill.BaseChaosHit > 0f || skill.GemTags.Any(t => t.Equals("chaos", StringComparison.OrdinalIgnoreCase));

        int eleCount = (hasCold ? 1 : 0) + (hasLight ? 1 : 0) + (hasFire ? 1 : 0);
        if (hasCold) c |= ConditionTokens.HasCold;
        if (hasLight) c |= ConditionTokens.HasLightning;
        if (hasFire) c |= ConditionTokens.HasFire;
        if (hasPhys) c |= ConditionTokens.HasPhys;
        if (hasChaos) c |= ConditionTokens.HasChaos;
        if (eleCount >= 2 || skill.WeaponBaseCategory.StartsWith("Ele", StringComparison.OrdinalIgnoreCase))
            c |= ConditionTokens.IsMultiEle | ConditionTokens.HasCold | ConditionTokens.HasLightning | ConditionTokens.HasFire;
        if (!skill.IsDoT) c |= ConditionTokens.IsCrit | ConditionTokens.IsLeeching;
        if (hasCurseOrMark)
        {
            c |= ConditionTokens.IsCursed;
            if (skill.IsAttack) c |= ConditionTokens.IsMarked;
        }
        if (isCi) c |= ConditionTokens.IsCI | ConditionTokens.IsLeeching;
        if (isDualWield) c |= ConditionTokens.IsDualWield | ConditionTokens.BlockedRecently;
        else if (!skill.UseTwoHandBaseline && !skill.WeaponBaseCategory.Contains("Bow", StringComparison.OrdinalIgnoreCase))
            c |= ConditionTokens.IsShield | ConditionTokens.BlockedRecently;
        if (skill.WeaponBaseCategory.Contains("Staff", StringComparison.OrdinalIgnoreCase))
            c |= ConditionTokens.UsingStaff | ConditionTokens.BlockedRecently;
        if (skill.WeaponBaseCategory.Contains("Wand", StringComparison.OrdinalIgnoreCase))
            c |= ConditionTokens.UsingWand;
        if (skill.GemTags.Any(t => t.Equals("channelling", StringComparison.OrdinalIgnoreCase)))
            c |= ConditionTokens.IsChannelling;
        if (skill.BaseBleedChance > 0.05f)
            c |= ConditionTokens.EnemyBleeding;
        if (skill.BasePoisonChance > 0.05f)
            c |= ConditionTokens.EnemyPoisoned;
        // Claws & Daggers natively enable Nightblade Elusive
        if (skill.IsAttack && (skill.WeaponBaseCategory.Contains("Claw", StringComparison.OrdinalIgnoreCase)
            || skill.WeaponBaseCategory.Contains("Dagger", StringComparison.OrdinalIgnoreCase)))
            c |= ConditionTokens.HasElusive;
        return c;
    }

    public static BilinearStatProfile CreateDefault(SkillBaseProfile skill, int gearTier = 1, bool isCi = false)
    {
        var conds = BuildDefaultConditions(skill, isCi);
        int ailments = ((conds & ConditionTokens.HasCold) != 0 ? 1 : 0)
            + ((conds & ConditionTokens.HasLightning) != 0 ? 1 : 0)
            + ((conds & ConditionTokens.HasFire) != 0 ? 1 : 0)
            + (skill.BasePoisonChance > 0.05f ? 1 : 0)
            + (skill.BaseBleedChance > 0.05f ? 1 : 0);
        float t = Math.Clamp(gearTier, 0, 3);
        bool isDexWeapon = skill.IsAttack && (
            skill.WeaponBaseCategory.Contains("Bow", StringComparison.OrdinalIgnoreCase)
            || skill.WeaponBaseCategory.Contains("Claw", StringComparison.OrdinalIgnoreCase)
            || skill.WeaponBaseCategory.Contains("Dagger", StringComparison.OrdinalIgnoreCase));
        float defStr = isCi ? 105f : (isDexWeapon ? 120f + t * 10f : 175f + t * 22f);
        float defDex = isDexWeapon ? 230f + t * 35f : (isCi ? 150f + t * 15f : 170f + t * 22f);
        float defInt = isCi ? (360f + t * 65f) : (isDexWeapon ? 125f + t * 10f : 175f + t * 22f);
        return new BilinearStatProfile(
            Str: defStr,
            Dex: defDex,
            Int: defInt,
            Omni: 0f,
            EnergyShield: isCi ? (6500f + t * 1800f) : (800f + t * 350f),
            Armour: isCi ? 6000f : (14000f + t * 6000f),
            Evasion: 14000f + t * 6000f,
            Mana: 900f + t * 250f,
            Life: isCi ? 1f : (4400f + t * 350f),
            Accuracy: skill.IsAttack ? (3200f + t * 300f) : 0f,
            PowerCharges: skill.IsDoT ? 0f : 3f,
            FrenzyCharges: skill.IsAttack ? 3f : 0f,
            EnduranceCharges: 3f,
            AilmentsOnEnemy: Math.Max(1f, ailments),
            Rage: skill.IsAttack && skill.IsMelee ? 25f : 0f,
            Level: 90f,
            Resonance: (conds & ConditionTokens.IsMultiEle) != 0 ? 50f : 0f,
            ElusiveEffect: (conds & ConditionTokens.HasElusive) != 0 ? 130f : 0f);
    }

    public static BilinearStatProfile CreateForSubspace(SkillBaseProfile skill, string axis, int gearTier = 2)
    {
        var b = CreateDefault(skill, gearTier, isCi: axis is "EsToDmg" or "Int");
        float t = Math.Clamp(gearTier, 0, 3);
        return axis switch
        {
            "EsToDmg" => b with { EnergyShield = 8500f + t * 1600f, Int = 450f + t * 80f, Life = 1f },
            "PowerCharge" => b with { PowerCharges = 8f + (t >= 2 ? 1f : 0f), FrenzyCharges = 8f, EnduranceCharges = 3f },
            "Str" => b with { Str = 900f + t * 220f },
            "Dex" => b with { Dex = 900f + t * 220f, Evasion = 32000f + t * 8000f },
            "Int" => b with { Int = 950f + t * 220f, EnergyShield = 8000f + t * 1500f, Life = 1f },
            "Omni" => b with { Omni = 850f + t * 200f },
            "Mana" => b with { Mana = 4200f + t * 1000f, Int = 420f + t * 80f },
            "ArmourStack" => b with { Armour = 65000f + t * 25000f },
            _ => b
        };
    }
}

/// <summary>
/// Compact value-type feature vector compiled directly from Path of Building Community's
/// live parsed ModList (zero regex!). Designed for hardware-agnostic CPU SIMD vectorization
/// (AVX2 / AVX-512 / SSE2 / NEON via System.Numerics.Vector&lt;float&gt;) over contiguous float lanes.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct ModFeatureVec
{
    // Flat added damage (average per hit before skill effectiveness)
    public float FlatPhys;
    public float FlatFire;
    public float FlatCold;
    public float FlatLight;
    public float FlatChaos;

    // Increased damage buckets (fractions: 0.50 = +50%)
    public float IncGeneric;
    public float IncPhys;
    public float IncFire;
    public float IncCold;
    public float IncLight;
    public float IncChaos;
    public float IncEle;
    public float IncDot;
    public float IncPoison;
    public float IncIgnite;
    public float IncBleed;

    // Additive log(1 + more) hit damage multipliers
    public float LogMoreHitGeneric;
    public float LogMoreHitPhys;
    public float LogMoreHitFire;
    public float LogMoreHitCold;
    public float LogMoreHitLight;
    public float LogMoreHitChaos;
    public float LogMoreHitEle;

    // Additive log(1 + more) ailment / DoT multipliers (separated from Hit so Deadly Ailments / Swift Affliction work!)
    public float LogMoreAilmentGeneric;
    public float LogMorePoison;
    public float LogMoreIgnite;
    public float LogMoreBleed;

    // Conversion fractions (0..1)
    public float PhysToLight;
    public float PhysToCold;
    public float PhysToFire;
    public float PhysToChaos;
    public float LightToCold;
    public float ColdToFire;

    // Gained as extra fractions
    public float PhysExtraFire;
    public float PhysExtraCold;
    public float PhysExtraLight;
    public float PhysExtraChaos;
    public float EleExtraChaos;

    // Ailment chances & duration
    public float PoisonChance;
    public float IgniteChance;
    public float BleedChance;
    public float IncAilmentDuration;

    // Speed, Crit, Penetration, Special
    public float IncSpeed;
    public float LogMoreSpeed;
    public float FlatCrit;      // 0.02 = +2% base crit
    public float IncCrit;       // 1.0 = +100% inc crit
    public float LogMoreCrit;   // additive log(1 + more/less crit chance): Controlled Destruction = log(0.20)
    public float CritMulti;     // 0.50 = +50% crit multi
    public float PenFire;
    public float PenCold;
    public float PenLight;
    public float PenChaos;
    public float ImpaleChance;
    public float ImpaleEffect;
    public float DoubleDamage;
    public float GemLevels;
    public float IncCooldownRecovery;
    public float IncAuraEffect;
    public float IncAreaOfEffect;

    // Defence / slot-tax signals (including Ward, Taken-As, and Recoup defensive engines)
    public float FlatLife;
    public float IncLife;
    public float TotalEleRes;
    public float FlatWard;
    public float IncWard;
    public float PhysTakenAsEle;
    public float LifeRecoup;
    public float EsRecoup;

    // Weapon replacement & Battlemage/Spellblade flat damage metrics (for unique weapons; 0 = non-weapon)
    public float WeaponPhysAvg;
    public float WeaponFireAvg;
    public float WeaponColdAvg;
    public float WeaponLightAvg;
    public float WeaponEleAvg;
    public float WeaponChaosAvg;
    public float WeaponAps;
    public float WeaponCrit;

    // Hard anti-synergy / mechanics flags
    public FeatureFlags Flags;

    // Count of contiguous additive float lanes from FlatPhys (0) through EsRecoup (66).
    internal const int AdditiveFloatLaneCount = 67;
    // Count of contiguous offensive float lanes from FlatPhys (0) through IncAreaOfEffect (58).
    internal const int OffensiveFloatLaneCount = 59;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AddInPlace(in ModFeatureVec o)
    {
        ref float dst = ref FlatPhys;
        ref float src = ref Unsafe.AsRef(in o.FlatPhys);
        int i = 0;

        if (Vector.IsHardwareAccelerated)
        {
            int step = Vector<float>.Count;
            int limit = AdditiveFloatLaneCount - step;
            for (; i <= limit; i += step)
            {
                var vd = Unsafe.ReadUnaligned<Vector<float>>(ref Unsafe.As<float, byte>(ref Unsafe.Add(ref dst, i)));
                var vs = Unsafe.ReadUnaligned<Vector<float>>(ref Unsafe.As<float, byte>(ref Unsafe.Add(ref src, i)));
                Unsafe.WriteUnaligned(ref Unsafe.As<float, byte>(ref Unsafe.Add(ref dst, i)), vd + vs);
            }
        }
        for (; i < AdditiveFloatLaneCount; i++)
            Unsafe.Add(ref dst, i) += Unsafe.Add(ref src, i);

        if (o.WeaponAps > 0)
        {
            WeaponPhysAvg = o.WeaponPhysAvg;
            WeaponFireAvg = o.WeaponFireAvg;
            WeaponColdAvg = o.WeaponColdAvg;
            WeaponLightAvg = o.WeaponLightAvg;
            WeaponEleAvg = o.WeaponEleAvg;
            WeaponChaosAvg = o.WeaponChaosAvg;
            WeaponAps = o.WeaponAps;
            WeaponCrit = o.WeaponCrit;
        }

        Flags |= o.Flags;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AddScaledInPlace(in ModFeatureVec o, float scale)
    {
        if (scale == 0f) return;
        ref float dst = ref FlatPhys;
        ref float src = ref Unsafe.AsRef(in o.FlatPhys);
        int i = 0;

        if (Vector.IsHardwareAccelerated)
        {
            int step = Vector<float>.Count;
            int limit = AdditiveFloatLaneCount - step;
            var vScale = new Vector<float>(scale);
            for (; i <= limit; i += step)
            {
                var vd = Unsafe.ReadUnaligned<Vector<float>>(ref Unsafe.As<float, byte>(ref Unsafe.Add(ref dst, i)));
                var vs = Unsafe.ReadUnaligned<Vector<float>>(ref Unsafe.As<float, byte>(ref Unsafe.Add(ref src, i)));
                Unsafe.WriteUnaligned(ref Unsafe.As<float, byte>(ref Unsafe.Add(ref dst, i)), vd + vs * vScale);
            }
        }
        for (; i < AdditiveFloatLaneCount; i++)
            Unsafe.Add(ref dst, i) += Unsafe.Add(ref src, i) * scale;

        Flags |= o.Flags;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool IsZeroOffense()
    {
        if (Flags != FeatureFlags.None) return false;
        ref float src = ref Unsafe.AsRef(in FlatPhys);
        int i = 0;
        if (Vector.IsHardwareAccelerated)
        {
            int step = Vector<float>.Count;
            int limit = OffensiveFloatLaneCount - step;
            var zero = Vector<float>.Zero;
            for (; i <= limit; i += step)
            {
                var v = Unsafe.ReadUnaligned<Vector<float>>(ref Unsafe.As<float, byte>(ref Unsafe.Add(ref src, i)));
                if (!Vector.EqualsAll(v, zero)) return false;
            }
        }
        for (; i < OffensiveFloatLaneCount; i++)
        {
            if (Unsafe.Add(ref src, i) != 0f) return false;
        }
        return true;
    }
}

/// <summary>
/// Per-skill baseline profile measured once directly in PoB Community (cached in SQLite).
/// Seeds the fast C# matrix screener with exact PoB base hit channels, speed, crit,
/// exact PoB ModFlag/KeywordFlag/SkillType/GemTag bitmasks, and compatible supports.
/// </summary>
public sealed class SkillBaseProfile
{
    public string SkillName { get; set; } = "";
    public string WeaponBaseCategory { get; set; } = "Staff";
    public bool UseTwoHandBaseline { get; set; } = true;
    public bool IsAttack { get; set; }
    public bool IsSpell { get; set; }
    public bool IsMelee { get; set; }
    public bool IsProjectile { get; set; }
    public bool IsArea { get; set; }
    public bool IsDoT { get; set; }
    public bool IsMinion { get; set; }
    public bool IsRetaliation { get; set; }
    public bool IsTriggered { get; set; }
    public bool IsTotem { get; set; }
    public bool IsBrand { get; set; }
    public bool IsTrap { get; set; }
    public bool IsMine { get; set; }
    public float BaseDuration { get; set; }
    public float BaseCooldown { get; set; }
    public float ActionCostPerSec { get; set; } = 1.0f;
    public string GrantedByUniqueName { get; set; } = "";
    public string GrantedSkillId { get; set; } = "";
    public int GrantedSkillLevel { get; set; }
    public uint SkillModFlags { get; set; }
    public uint SkillKeywordFlags { get; set; }
    public List<int> SkillTypes { get; set; } = new();
    public List<string> GemTags { get; set; } = new();
    public float BasePhysHit { get; set; }
    public float BaseFireHit { get; set; }
    public float BaseColdHit { get; set; }
    public float BaseLightHit { get; set; }
    public float BaseChaosHit { get; set; }
    public float BaseSpeed { get; set; }
    public float BaseCritChance { get; set; }     // 0..1
    public float AddedDamageEffectiveness { get; set; } = 1.0f;
    public float BasePoisonChance { get; set; }
    public float BaseIgniteChance { get; set; }
    public float BaseBleedChance { get; set; }
    public float BaseCombinedDps { get; set; }
    public float BaselineWeaponPhysAvg { get; set; }
    public float BaselineWeaponAps { get; set; }
    public float BaselineWeaponCrit { get; set; }
    public float BaseSkillDamageMult { get; set; } = 1.0f;
    /// <summary>
    /// Self-discovered dimensionless PoB log-log DPS elasticities d(ln DPS)/d(ln Stat)
    /// probed directly in LuaJIT for core resources &amp; attributes (Life, EnergyShield, Mana,
    /// Armour, Evasion, Str, Dex, Int). Zero hardcoded skill-name lists!
    /// </summary>
    public Dictionary<string, float> StatDpsElasticities { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public float GetStatDpsElasticity(string statName)
        => StatDpsElasticities is not null && StatDpsElasticities.TryGetValue(statName, out var e) ? e : 0f;

    public float LifeDpsElasticity => GetStatDpsElasticity("Life");
    public float EsDpsElasticity => GetStatDpsElasticity("EnergyShield");
    public float ManaDpsElasticity => GetStatDpsElasticity("Mana");
    public float ArmourDpsElasticity => GetStatDpsElasticity("Armour");
    public float EvasionDpsElasticity => GetStatDpsElasticity("Evasion");
    public float StrDpsElasticity => GetStatDpsElasticity("Str");
    public float DexDpsElasticity => GetStatDpsElasticity("Dex");
    public float IntDpsElasticity => GetStatDpsElasticity("Int");
    public bool HasIntrinsicResourceScaling =>
        LifeDpsElasticity >= 0.15f || EsDpsElasticity >= 0.15f || ManaDpsElasticity >= 0.15f
        || ArmourDpsElasticity >= 0.15f || EvasionDpsElasticity >= 0.15f;

    public List<string> CompatibleSupports { get; set; } = new();

    public SkillBaseProfile CloneWithCompatibleSupports(List<string> compatibleSupports)
    {
        var clone = (SkillBaseProfile)MemberwiseClone();
        clone.CompatibleSupports = compatibleSupports;
        return clone;
    }
}

public sealed class ExtraSupportInfo
{
    public string Name { get; set; } = "";
    public string SkillId { get; set; } = "";
    public int Level { get; set; } = 1;
    public string Slot { get; set; } = "Body Armour";
    public bool IsTrigger { get; set; }
    public double Cooldown { get; set; }
    public string TriggerCondition { get; set; } = "";
}

/// <summary>
/// A single tag-gated modifier contribution exported directly from PoB's ModList.
/// Evaluated against any skill using PoB's exact ModFlag, KeywordFlag, SkillType, SocketedInSlot, and GemTag rules.
/// </summary>
public sealed class TaggedModDelta
{
    public uint ModFlags { get; set; }
    public uint KeywordFlags { get; set; }
    public uint ModFlagOr { get; set; }
    public uint KeywordFlagAnd { get; set; }
    public int[]? RequiredSkillTypes { get; set; }
    public int[]? ExcludedSkillTypes { get; set; }
    public string[]? RequiredGemTags { get; set; }
    public string? SocketedInSlot { get; set; }
    // Law 1: Producer-gated Condition bitmask & PoB PerStat/Multiplier bilinear scaling coefficients
    public uint RequiredConditions { get; set; }
    public uint ExcludedConditions { get; set; }
    public string? BilinearAxis { get; set; }
    public float BilinearDiv { get; set; } = 1f;
    public float BilinearMaxStacks { get; set; } = 0f; // 0 = uncapped
    public ModFeatureVec Delta;
}

/// <summary>
/// Tag-preserving PoB feature representation for one Support Gem or Unique Item.
/// BaseVec holds unconditional stats; TaggedDeltas holds every tag/flag/slot-gated mod;
/// ExtraSupports holds built-in pseudo-links and item triggers.
/// </summary>
public sealed class TaggedItemFeature
{
    public ModFeatureVec BaseVec;
    public List<TaggedModDelta> TaggedDeltas { get; set; } = new();
    public List<ExtraSupportInfo> ExtraSupports { get; set; } = new();
    public string[]? AllowedWeaponTypes { get; set; }
    public int MaxSockets { get; set; }
    public uint WeaponModFlags { get; set; }
    public bool IsWeapon { get; set; }
    public bool IsTwoHand { get; set; }
    public bool IsShield { get; set; }
}

/// <summary>
/// Live Coupled Evaluation Context Tensor C(x): dynamically tracks the active weapon class,
/// handedness, offhand topology (Shield / DualWield / Quiver / 2H), PoB ModFlags, KeywordFlags,
/// ConditionTokens, and BilinearStatProfile so PassiveTreeSolver, ModFeatureDomain, and Support
/// filtering always project against the ACTUAL equipped state rather than a frozen initial baseline!
/// </summary>
public sealed record EvalContextState(
    uint EffectiveModFlags,
    uint EffectiveKwFlags,
    ConditionTokens Conditions,
    BilinearStatProfile Stats,
    string WeaponClass,
    bool IsTwoHand,
    string OffhandMode,
    bool IsCI = false)
{
    public bool UsesShield => !IsTwoHand
        && !WeaponClass.Contains("Bow", StringComparison.OrdinalIgnoreCase)
        && !OffhandMode.Equals("DualWield", StringComparison.OrdinalIgnoreCase);

    public bool IsDualWield => !IsTwoHand
        && !WeaponClass.Contains("Bow", StringComparison.OrdinalIgnoreCase)
        && OffhandMode.Equals("DualWield", StringComparison.OrdinalIgnoreCase);

    public bool UsesStaff => WeaponClass.Contains("Staff", StringComparison.OrdinalIgnoreCase);

    public string ContextKey =>
        $"{WeaponClass}|{(IsTwoHand ? "2H" : "1H")}|{OffhandMode}|{(uint)Conditions}|{EffectiveModFlags}|{EffectiveKwFlags}|{(IsCI ? 1 : 0)}|{(int)(Stats.Str / 100)}|{(int)(Stats.Int / 100)}|{(int)(Stats.PowerCharges)}";

    public static EvalContextState FromSkillAndTopology(
        SkillBaseProfile skill,
        string? weaponClass = null,
        bool? isTwoHand = null,
        string? offhandMode = null,
        int gearTier = 1,
        bool isCi = false,
        string scalingAxis = "",
        BilinearStatProfile? statsOverride = null,
        ConditionTokens? extraConditions = null)
    {
        string wep = string.IsNullOrWhiteSpace(weaponClass) ? skill.WeaponBaseCategory : weaponClass;
        bool use2H = isTwoHand ?? skill.UseTwoHandBaseline;
        string oh = offhandMode ?? (wep.Contains("Bow", StringComparison.OrdinalIgnoreCase) ? "Quiver" : (use2H ? "None" : "Shield"));

        uint wf = ModFeatureTable.WeaponCategoryToModFlags(wep, use2H);
        uint effModFlags = (skill.IsAttack && wf != 0)
            ? (skill.SkillModFlags & ~ModFeatureTable.ModFlagWeaponMask) | wf
            : skill.SkillModFlags;
        uint effKwFlags = skill.SkillKeywordFlags;
        if (skill.IsAttack && wf != 0)
        {
            if ((wf & ModFeatureTable.ModFlagBow) != 0) effKwFlags |= ModFeatureTable.KwFlagBow;
            else effKwFlags &= ~ModFeatureTable.KwFlagBow;
        }

        bool isDw = !use2H && oh.Equals("DualWield", StringComparison.OrdinalIgnoreCase);
        bool isShield = !use2H && !wep.Contains("Bow", StringComparison.OrdinalIgnoreCase) && !isDw;

        var conds = BilinearStatProfile.BuildDefaultConditions(skill, isCi: isCi, isDualWield: isDw);
        // Re-sync weapon-dependent conditions dynamically against the ACTUAL active weapon class!
        conds &= ~(ConditionTokens.IsDualWield | ConditionTokens.IsShield | ConditionTokens.HasElusive
            | ConditionTokens.UsingStaff | ConditionTokens.UsingWand | ConditionTokens.BlockedRecently);
        if (isDw) conds |= ConditionTokens.IsDualWield | ConditionTokens.BlockedRecently;
        else if (isShield) conds |= ConditionTokens.IsShield | ConditionTokens.BlockedRecently;
        if (wep.Contains("Staff", StringComparison.OrdinalIgnoreCase))
            conds |= ConditionTokens.UsingStaff | ConditionTokens.BlockedRecently;
        if (wep.Contains("Wand", StringComparison.OrdinalIgnoreCase))
            conds |= ConditionTokens.UsingWand;
        if (skill.IsAttack && (wep.Contains("Claw", StringComparison.OrdinalIgnoreCase) || wep.Contains("Dagger", StringComparison.OrdinalIgnoreCase)))
            conds |= ConditionTokens.HasElusive;
        if (scalingAxis.Equals("PowerCharge", StringComparison.OrdinalIgnoreCase))
            conds |= ConditionTokens.HasPowerChg | ConditionTokens.HasFrenzyChg;
        if (extraConditions.HasValue)
            conds |= extraConditions.Value;

        var stats = statsOverride ?? (!string.IsNullOrWhiteSpace(scalingAxis)
            ? BilinearStatProfile.CreateForSubspace(skill, scalingAxis, gearTier)
            : BilinearStatProfile.CreateDefault(skill, gearTier, isCi));

        return new EvalContextState(effModFlags, effKwFlags, conds, stats, wep, use2H, oh, isCi);
    }
}

/// <summary>
/// Skill-specific factored 3-matrix feature tables compiled from TaggedItemFeatures in ~0.3 ms:
///   - SupportFeatures:        M_link (supports for this skill)
///   - UniqueGlobalFeatures:   M_global (global non-socket-local mods + weapon flat + coupling flags)
///   - UniqueSlotLocalFeatures: M_slot[item][slot] (socket-local mods + free ExtraSupport pseudo-links)
///   - UniqueFeatures:         Combined Global + Body Armour Local (convenience view)
/// </summary>
public sealed class ModFeatureDomain
{
    public string ActiveWeaponClass { get; set; } = "";
    public Dictionary<string, ModFeatureVec> SupportFeatures { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string[]?> SupportAllowedWeaponTypes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ModFeatureVec> UniqueFeatures { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ModFeatureVec> UniqueGlobalFeatures { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Dictionary<string, ModFeatureVec>> UniqueSlotLocalFeatures { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<ExtraSupportInfo>> UniqueExtraSupports { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> UniqueMaxSockets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsSupportCompatibleWithWeapon(string supportName, string? weaponClassOverride = null)
    {
        if (!SupportAllowedWeaponTypes.TryGetValue(supportName, out var allowed) || allowed is null || allowed.Length == 0)
            return true;
        string wep = string.IsNullOrWhiteSpace(weaponClassOverride) ? ActiveWeaponClass : weaponClassOverride;
        if (string.IsNullOrWhiteSpace(wep) || wep.Equals("Spell", StringComparison.OrdinalIgnoreCase))
            return true;
        return ModFeatureTable.WeaponMatchesAllowedTypes(wep, allowed);
    }

    public ModFeatureVec GetUniqueVecForSocketSlot(string uniqueName, string? activeSkillSlot)
    {
        UniqueGlobalFeatures.TryGetValue(uniqueName, out var vec);
        if (!string.IsNullOrEmpty(activeSkillSlot)
            && UniqueSlotLocalFeatures.TryGetValue(uniqueName, out var bySlot)
            && bySlot.TryGetValue(activeSkillSlot, out var localVec))
        {
            vec.AddInPlace(in localVec);
        }
        return vec;
    }
}

public sealed class ModFeatureTable
{
    // Exact PoB Global.lua ModFlag & KeywordFlag bit constants (verified verbatim from Global.lua:105-134!)
    public const uint ModFlagWeapon       = 0x00002000u;
    public const uint ModFlagAxe          = 0x00010000u;
    public const uint ModFlagBow          = 0x00020000u;
    public const uint ModFlagClaw         = 0x00040000u;
    public const uint ModFlagDagger       = 0x00080000u;
    public const uint ModFlagMace         = 0x00100000u;
    public const uint ModFlagStaff        = 0x00200000u;
    public const uint ModFlagSword        = 0x00400000u;
    public const uint ModFlagWand         = 0x00800000u;
    public const uint ModFlagWeaponMelee  = 0x04000000u;
    public const uint ModFlagWeaponRanged = 0x08000000u;
    public const uint ModFlagWeapon1H     = 0x10000000u;
    public const uint ModFlagWeapon2H     = 0x20000000u;
    public const uint ModFlagWeaponMask   = 0x2FFF0000u;

    public const uint KwFlagPhysical     = 0x00000010u;
    public const uint KwFlagFire         = 0x00000020u;
    public const uint KwFlagCold         = 0x00000040u;
    public const uint KwFlagLightning    = 0x00000080u;
    public const uint KwFlagChaos        = 0x00000100u;
    public const uint KwFlagBow          = 0x00000400u;
    public const uint KwFlagPhysicalDot  = 0x01000000u;
    public const uint KwFlagLightningDot = 0x02000000u;
    public const uint KwFlagColdDot      = 0x04000000u;
    public const uint KwFlagFireDot      = 0x08000000u;
    public const uint KwFlagChaosDot     = 0x10000000u;
    public const uint KwFlagMatchAll     = 0x40000000u;

    public static uint WeaponCategoryToModFlags(string? weaponCategory, bool isTwoHand)
    {
        if (string.IsNullOrWhiteSpace(weaponCategory) || weaponCategory.Equals("Spell", StringComparison.OrdinalIgnoreCase)
            || weaponCategory.Equals("ArmourShield", StringComparison.OrdinalIgnoreCase)
            || weaponCategory.Equals("None", StringComparison.OrdinalIgnoreCase))
            return 0u;

        uint wf = ModFlagWeapon;
        bool ranged = false;
        if (weaponCategory.Contains("Bow", StringComparison.OrdinalIgnoreCase)) { wf |= ModFlagBow; ranged = true; isTwoHand = true; }
        else if (weaponCategory.Contains("Wand", StringComparison.OrdinalIgnoreCase)) { wf |= ModFlagWand; ranged = true; isTwoHand = false; }
        else if (weaponCategory.Contains("Claw", StringComparison.OrdinalIgnoreCase)) { wf |= ModFlagClaw; isTwoHand = false; }
        else if (weaponCategory.Contains("Dagger", StringComparison.OrdinalIgnoreCase)) { wf |= ModFlagDagger; isTwoHand = false; }
        else if (weaponCategory.Contains("Sword", StringComparison.OrdinalIgnoreCase))
        {
            wf |= ModFlagSword;
            if (weaponCategory.Contains("Two Handed", StringComparison.OrdinalIgnoreCase)) isTwoHand = true;
            else if (weaponCategory.Contains("One Handed", StringComparison.OrdinalIgnoreCase) || weaponCategory.Equals("EleSword", StringComparison.OrdinalIgnoreCase)) isTwoHand = false;
        }
        else if (weaponCategory.Contains("Axe", StringComparison.OrdinalIgnoreCase))
        {
            wf |= ModFlagAxe;
            if (weaponCategory.Contains("Two Handed", StringComparison.OrdinalIgnoreCase)) isTwoHand = true;
            else if (weaponCategory.Contains("One Handed", StringComparison.OrdinalIgnoreCase)) isTwoHand = false;
        }
        else if (weaponCategory.Contains("Mace", StringComparison.OrdinalIgnoreCase) || weaponCategory.Contains("Sceptre", StringComparison.OrdinalIgnoreCase))
        {
            wf |= ModFlagMace;
            if (weaponCategory.Contains("Two Handed", StringComparison.OrdinalIgnoreCase)) isTwoHand = true;
            else if (weaponCategory.Contains("One Handed", StringComparison.OrdinalIgnoreCase) || weaponCategory.Contains("Sceptre", StringComparison.OrdinalIgnoreCase)) isTwoHand = false;
        }
        else if (weaponCategory.Contains("Staff", StringComparison.OrdinalIgnoreCase)) { wf |= ModFlagStaff; isTwoHand = true; }
        else return 0u;

        wf |= ranged ? ModFlagWeaponRanged : ModFlagWeaponMelee;
        wf |= isTwoHand ? ModFlagWeapon2H : ModFlagWeapon1H;
        return wf;
    }

    public static bool WeaponMatchesAllowedTypes(string weaponCategory, IReadOnlyList<string> allowedTypes)
    {
        if (allowedTypes.Count == 0) return true;
        string canonical = weaponCategory switch
        {
            "EleBow" => "Bow",
            "EleClaw" => "Claw",
            "EleWand" => "Wand",
            "EleSword" => "One Handed Sword",
            _ => weaponCategory
        };
        foreach (var a in allowedTypes)
        {
            if (canonical.Equals(a, StringComparison.OrdinalIgnoreCase)) return true;
            if (canonical.Contains("Sword", StringComparison.OrdinalIgnoreCase) && a.Contains("Sword", StringComparison.OrdinalIgnoreCase)
                && canonical.Contains("Two Handed", StringComparison.OrdinalIgnoreCase) == a.Contains("Two Handed", StringComparison.OrdinalIgnoreCase)) return true;
            if (canonical.Contains("Axe", StringComparison.OrdinalIgnoreCase) && a.Contains("Axe", StringComparison.OrdinalIgnoreCase)
                && canonical.Contains("Two Handed", StringComparison.OrdinalIgnoreCase) == a.Contains("Two Handed", StringComparison.OrdinalIgnoreCase)) return true;
            if (canonical.Contains("Mace", StringComparison.OrdinalIgnoreCase) && a.Contains("Mace", StringComparison.OrdinalIgnoreCase)
                && canonical.Contains("Two Handed", StringComparison.OrdinalIgnoreCase) == a.Contains("Two Handed", StringComparison.OrdinalIgnoreCase)) return true;
            if (canonical.Contains("Dagger", StringComparison.OrdinalIgnoreCase) && a.Contains("Dagger", StringComparison.OrdinalIgnoreCase)) return true;
            if (canonical.Contains("Staff", StringComparison.OrdinalIgnoreCase) && a.Contains("Staff", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public Dictionary<string, TaggedItemFeature> Supports { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, TaggedItemFeature> Uniques { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Compiles an exact per-skill factored 3-matrix ModFeatureDomain using Path of Building's own
    /// ModFlag, MatchKeywordFlags, SkillType, SocketedInSlot, ExtraSupport, and calcLib.gemIsType rules (~0.3 ms/skill).
    /// When an EvalContextState is provided, dynamically resolves ALL weapon-class, topology, and condition bits!
    /// </summary>
    public ModFeatureDomain BuildSkillDomain(
        SkillBaseProfile skill,
        BilinearStatProfile? statProfile = null,
        ConditionTokens? activeConditions = null,
        int gearTier = 1,
        EvalContextState? context = null)
    {
        var skillTypeSet = skill.SkillTypes.Count > 0 ? new HashSet<int>(skill.SkillTypes) : null;
        var gemTagSet = new HashSet<string>(skill.GemTags, StringComparer.OrdinalIgnoreCase);
        var compatSupportSet = new HashSet<string>(skill.CompatibleSupports, StringComparer.OrdinalIgnoreCase);
        string skillNameLower = skill.SkillName.ToLowerInvariant();
        string skillBaseNameLower = skillNameLower.StartsWith("vaal ", StringComparison.Ordinal)
            ? skillNameLower[5..]
            : skillNameLower;

        var effStatProfile = context?.Stats ?? statProfile ?? BilinearStatProfile.CreateDefault(skill, gearTier);
        var effConditions = context?.Conditions ?? activeConditions ?? BilinearStatProfile.BuildDefaultConditions(skill);

        uint baseSkillModFlags = context?.EffectiveModFlags ?? skill.SkillModFlags;
        uint baseSkillKwFlags = context?.EffectiveKwFlags ?? skill.SkillKeywordFlags;

        // Populate DoT element keyword bits ONLY if the skill actually has DamageOverTime
        if (skill.IsDoT)
        {
            if ((baseSkillKwFlags & KwFlagPhysical) != 0) baseSkillKwFlags |= KwFlagPhysicalDot;
            if ((baseSkillKwFlags & KwFlagFire) != 0) baseSkillKwFlags |= KwFlagFireDot;
            if ((baseSkillKwFlags & KwFlagCold) != 0) baseSkillKwFlags |= KwFlagColdDot;
            if ((baseSkillKwFlags & KwFlagLightning) != 0) baseSkillKwFlags |= KwFlagLightningDot;
            if ((baseSkillKwFlags & KwFlagChaos) != 0) baseSkillKwFlags |= KwFlagChaosDot;
        }

        var domain = new ModFeatureDomain
        {
            ActiveWeaponClass = context?.WeaponClass ?? skill.WeaponBaseCategory
        };

        // 1. Resolve support matrix M_link first so ExtraSupport pseudo-links can fold exact support vectors!
        foreach (var (name, item) in Supports)
        {
            var (gVec, _) = ResolveForSkill(
                item, skill, baseSkillModFlags, baseSkillKwFlags,
                skillTypeSet, gemTagSet, skillNameLower, skillBaseNameLower,
                effStatProfile, effConditions, isUnique: false, gearTier: gearTier);
            domain.SupportFeatures[name] = gVec;
            if (item.AllowedWeaponTypes is { Length: > 0 })
                domain.SupportAllowedWeaponTypes[name] = item.AllowedWeaponTypes;
        }

        // 2. Resolve unique global matrix M_global and per-slot local matrix M_slot[slot]
        foreach (var (name, item) in Uniques)
        {
            var (globalVec, slotLocals) = ResolveForSkill(
                item, skill, baseSkillModFlags, baseSkillKwFlags,
                skillTypeSet, gemTagSet, skillNameLower, skillBaseNameLower,
                effStatProfile, effConditions, isUnique: true, gearTier: gearTier);

            // Fold compatible free ExtraSupport pseudo-links (e.g. The Covenant Lv29 Added Chaos,
            // Pledge of Hands Greater Spell Echo, Thunderfist Lv30 Added Lightning) into M_slot[slot]!
            if (item.ExtraSupports.Count > 0)
            {
                domain.UniqueExtraSupports[name] = item.ExtraSupports;
                foreach (var es in item.ExtraSupports)
                {
                    if (es.IsTrigger) continue;
                    if (!string.IsNullOrEmpty(es.Name)
                        && compatSupportSet.Contains(es.Name)
                        && domain.SupportFeatures.TryGetValue(es.Name, out var supVec))
                    {
                        string sl = string.IsNullOrEmpty(es.Slot) ? "Body Armour" : es.Slot;
                        slotLocals ??= new Dictionary<string, ModFeatureVec>(StringComparer.Ordinal);
                        slotLocals.TryGetValue(sl, out var curLocal);
                        // High-level built-in pseudo-link (e.g., Lv29 Added Chaos / Lv30 Added Lightning) scales ~1.25x over Lv20
                        var scaledSup = supVec;
                        if (es.Level >= 25)
                        {
                            float lvlScale = 1.0f + Math.Min(0.65f, (es.Level - 20) * 0.045f);
                            scaledSup.FlatPhys *= lvlScale;
                            scaledSup.FlatFire *= lvlScale;
                            scaledSup.FlatCold *= lvlScale;
                            scaledSup.FlatLight *= lvlScale;
                            scaledSup.FlatChaos *= lvlScale;
                        }
                        curLocal.AddInPlace(in scaledSup);
                        slotLocals[sl] = curLocal;
                    }
                    else if (es.SkillId.Contains("GreaterSpellEcho", StringComparison.OrdinalIgnoreCase) && skill.IsSpell)
                    {
                        string sl = string.IsNullOrEmpty(es.Slot) ? "Weapon 1" : es.Slot;
                        slotLocals ??= new Dictionary<string, ModFeatureVec>(StringComparer.Ordinal);
                        slotLocals.TryGetValue(sl, out var curLocal);
                        curLocal.LogMoreHitGeneric += MathF.Log(1.38f);
                        curLocal.LogMoreSpeed += MathF.Log(1.25f);
                        slotLocals[sl] = curLocal;
                    }
                }
            }

            if (skill.IsMinion)
            {
                // Two-actor fiber isolation: player-only offense on UniqueItems does not apply to minions
                // (keep only +GemLevels and flat defensive markers; Minion:* pullback supplies exact minion offense).
                var kept = new ModFeatureVec
                {
                    GemLevels = globalVec.GemLevels,
                    IncAuraEffect = globalVec.IncAuraEffect,
                    FlatLife = globalVec.FlatLife,
                    IncLife = globalVec.IncLife,
                    TotalEleRes = globalVec.TotalEleRes,
                    Flags = globalVec.Flags
                };
                globalVec = kept;
            }

            domain.UniqueGlobalFeatures[name] = globalVec;
            domain.UniqueMaxSockets[name] = item.MaxSockets;
            if (slotLocals is { Count: > 0 })
                domain.UniqueSlotLocalFeatures[name] = slotLocals;

            // Default UniqueFeatures = Global + Body Armour local (preserves backward compatibility)
            var combinedBody = globalVec;
            if (slotLocals is not null && slotLocals.TryGetValue("Body Armour", out var bodyLocal))
                combinedBody.AddInPlace(in bodyLocal);
            domain.UniqueFeatures[name] = combinedBody;
        }

        return domain;
    }

    private static (ModFeatureVec Global, Dictionary<string, ModFeatureVec>? SlotLocals) ResolveForSkill(
        TaggedItemFeature item,
        SkillBaseProfile skill,
        uint baseSkillModFlags,
        uint baseSkillKwFlags,
        HashSet<int>? skillTypeSet,
        HashSet<string> gemTagSet,
        string skillNameLower,
        string skillBaseNameLower,
        in BilinearStatProfile statProfile,
        ConditionTokens activeConditions,
        bool isUnique,
        int gearTier = 1)
    {
        var globalAcc = item.BaseVec;
        Dictionary<string, ModFeatureVec>? slotLocals = null;

        // If evaluating a unique weapon, substitute that weapon's own ModFlag weapon-class bits
        uint effModFlags = baseSkillModFlags;
        uint effKwFlags = baseSkillKwFlags;
        var itemConds = activeConditions;
        if ((globalAcc.Flags & FeatureFlags.GrantsElusive) != 0)
            itemConds |= ConditionTokens.HasElusive;

        if (isUnique && item.IsWeapon && item.WeaponModFlags != 0)
        {
            effModFlags = (baseSkillModFlags & ~ModFlagWeaponMask) | item.WeaponModFlags;
            if ((item.WeaponModFlags & ModFlagWeapon1H) != 0 && (item.WeaponModFlags & ModFlagWeaponMelee) != 0)
                globalAcc.Flags |= FeatureFlags.OneHandMeleeWeapon;

            if ((item.WeaponModFlags & ModFlagStaff) != 0)
                itemConds |= ConditionTokens.UsingStaff | ConditionTokens.BlockedRecently;
            else
                itemConds &= ~ConditionTokens.UsingStaff;

            if ((item.WeaponModFlags & ModFlagWand) != 0)
                itemConds |= ConditionTokens.UsingWand;
            else
                itemConds &= ~ConditionTokens.UsingWand;

            if (skill.IsAttack)
            {
                if ((item.WeaponModFlags & ModFlagBow) != 0) effKwFlags |= KwFlagBow;
                else effKwFlags &= ~KwFlagBow;
                if ((item.WeaponModFlags & (ModFlagClaw | ModFlagDagger)) != 0) itemConds |= ConditionTokens.HasElusive;
                else itemConds &= ~ConditionTokens.HasElusive;
            }
        }

        foreach (var d in item.TaggedDeltas)
        {
            if (!MatchesDelta(d, effModFlags, effKwFlags, skillTypeSet, gemTagSet, skillNameLower, skillBaseNameLower, itemConds))
                continue;

            float scale = ComputeBilinearScale(d, in statProfile);
            if (scale <= 0f) continue;

            if (!string.IsNullOrEmpty(d.SocketedInSlot))
            {
                slotLocals ??= new Dictionary<string, ModFeatureVec>(StringComparer.Ordinal);
                slotLocals.TryGetValue(d.SocketedInSlot, out var slAcc);
                if (scale == 1f) slAcc.AddInPlace(in d.Delta);
                else slAcc.AddScaledInPlace(in d.Delta, scale);
                slotLocals[d.SocketedInSlot] = slAcc;
            }
            else
            {
                if (scale == 1f) globalAcc.AddInPlace(in d.Delta);
                else globalAcc.AddScaledInPlace(in d.Delta, scale);
            }
        }

        // For spells: keep WeaponPhys/Fire/Cold/Light/ChaosAvg intact for Battlemage / Spellblade coupling!
        // Subtract tier-accurate baseline rare caster weapon/shield matching pob_bridge.lua (lines 226-465)!
        if (isUnique && !skill.IsAttack)
        {
            int t = Math.Clamp(gearTier, 0, 3);
            if (item.IsWeapon)
            {
                float wGems = t >= 3 ? 1.35f : (t >= 1 ? 0.85f : 0.0f);
                float wInc = t >= 3 ? 1.05f : (t == 2 ? 0.90f : (t == 1 ? 0.75f : 0.55f));
                float wSpd = t >= 3 ? 0.22f : (t == 2 ? 0.18f : (t == 1 ? 0.15f : 0.10f));
                float wCrit = t == 2 ? 0.45f : 0.0f; // T0/T1/T3 rare Profane Wands in pob_bridge.lua have CritMulti, NOT Spell Crit!
                globalAcc.GemLevels -= wGems;
                globalAcc.IncGeneric -= wInc;
                globalAcc.IncSpeed -= wSpd;
                globalAcc.IncCrit -= wCrit;
                if (item.IsTwoHand)
                {
                    // Replacing both 1H wand + caster shield (keep gentle enough so Annihilating Light / Pledge aren't pruned before PoB!)
                    globalAcc.GemLevels -= (t >= 2 ? 0.65f : 0.25f);
                    globalAcc.IncGeneric -= (t >= 2 ? 0.55f : 0.35f);
                    globalAcc.IncCrit -= (t >= 2 ? 0.45f : 0.30f);
                }
            }
            else if (item.IsShield)
            {
                globalAcc.GemLevels -= (t >= 2 ? 0.75f : 0.0f);
                globalAcc.IncGeneric -= (t >= 2 ? 0.55f : 0.35f);
                globalAcc.IncCrit -= (t >= 2 ? 0.50f : 0.35f);
            }
        }

        return (globalAcc, slotLocals);
    }

    public static ModFeatureVec ResolveTaggedVecForSkill(
        in ModFeatureVec baseVec,
        List<TaggedModDelta> deltas,
        uint skillModFlags,
        uint skillKwFlags,
        HashSet<int>? skillTypeSet,
        HashSet<string> gemTagSet,
        string skillNameLower,
        string skillBaseNameLower,
        ConditionTokens activeConditions = ConditionTokens.IsCrit | ConditionTokens.IsLeeching | ConditionTokens.IsCursed,
        in BilinearStatProfile statProfile = default)
    {
        var acc = baseVec;
        bool hasStatProf = statProfile.Level > 0f;
        for (int i = 0; i < deltas.Count; i++)
        {
            var d = deltas[i];
            if (!string.IsNullOrEmpty(d.SocketedInSlot)) continue;
            if (!MatchesDelta(d, skillModFlags, skillKwFlags, skillTypeSet, gemTagSet, skillNameLower, skillBaseNameLower, activeConditions))
                continue;
            if (!string.IsNullOrEmpty(d.BilinearAxis))
            {
                if (!hasStatProf) continue;
                float sc = ComputeBilinearScale(d, in statProfile);
                if (sc > 0f) acc.AddScaledInPlace(in d.Delta, sc);
            }
            else
            {
                acc.AddInPlace(in d.Delta);
            }
        }
        return acc;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float ComputeBilinearScale(TaggedModDelta d, in BilinearStatProfile statProfile)
    {
        if (string.IsNullOrEmpty(d.BilinearAxis)) return 1f;
        float raw = statProfile.GetAxisValue(d.BilinearAxis);
        if (raw <= 0f) return 0f;
        float div = d.BilinearDiv > 0f ? d.BilinearDiv : 1f;
        float stacks = raw / div;
        if (d.BilinearMaxStacks > 0f && stacks > d.BilinearMaxStacks)
            stacks = d.BilinearMaxStacks;
        return stacks;
    }

    public static bool MatchKeywordFlags(uint skillKw, uint modKw)
    {
        uint modMasked = modKw & ~KwFlagMatchAll;
        if (modMasked == 0) return true;
        uint skillMasked = skillKw & ~KwFlagMatchAll;
        return (modKw & KwFlagMatchAll) != 0
            ? (skillMasked & modMasked) == modMasked
            : (skillMasked & modMasked) != 0;
    }

    private static bool MatchesDelta(
        TaggedModDelta d,
        uint skillModFlags,
        uint skillKwFlags,
        HashSet<int>? skillTypeSet,
        HashSet<string> gemTagSet,
        string skillNameLower,
        string skillBaseNameLower,
        ConditionTokens activeConditions)
    {
        if (d.RequiredConditions != 0 && ((uint)activeConditions & d.RequiredConditions) != d.RequiredConditions)
            return false;

        if (d.ExcludedConditions != 0 && ((uint)activeConditions & d.ExcludedConditions) != 0)
            return false;

        if (d.ModFlags != 0 && (skillModFlags & d.ModFlags) != d.ModFlags)
            return false;

        if (d.ModFlagOr != 0 && (skillModFlags & d.ModFlagOr) == 0)
            return false;

        if (d.KeywordFlags != 0 && !MatchKeywordFlags(skillKwFlags, d.KeywordFlags))
            return false;

        if (d.KeywordFlagAnd != 0 && (skillKwFlags & d.KeywordFlagAnd) != d.KeywordFlagAnd)
            return false;

        if (d.RequiredSkillTypes is { Length: > 0 })
        {
            if (skillTypeSet is null) return false;
            foreach (int st in d.RequiredSkillTypes)
                if (!skillTypeSet.Contains(st)) return false;
        }

        if (d.ExcludedSkillTypes is { Length: > 0 } && skillTypeSet is not null)
        {
            foreach (int st in d.ExcludedSkillTypes)
                if (skillTypeSet.Contains(st)) return false;
        }

        if (d.RequiredGemTags is { Length: > 0 })
        {
            foreach (string kw in d.RequiredGemTags)
                if (!MatchesGemType(kw, gemTagSet, skillNameLower, skillBaseNameLower))
                    return false;
        }

        return true;
    }

    /// <summary>
    /// Exact C# port of PoB's calcLib.gemIsType(gem, type, true) in Modules/CalcTools.lua.
    /// </summary>
    public static bool MatchesGemType(string rawType, HashSet<string> gemTags, string skillNameLower, string skillBaseNameLower)
    {
        string type = rawType.Trim().ToLowerInvariant();
        if (type.Length == 0 || type == "all" || type == "all_skill") return true;
        if (type == "elemental")
            return gemTags.Contains("fire") || gemTags.Contains("cold") || gemTags.Contains("lightning");
        if (type == "aoe")
            return gemTags.Contains("area") || gemTags.Contains("aoe");
        if (type == "trap or mine")
            return gemTags.Contains("trap") || gemTags.Contains("mine");
        if (type is "active skill" or "active_skill" or "grants_active_skill" or "skill")
            return !gemTags.Contains("support");
        if (type == "non-vaal")
            return !gemTags.Contains("vaal");
        if (type == "non-exceptional")
            return !gemTags.Contains("exceptional");
        if (type == skillNameLower || type == skillBaseNameLower)
            return true;
        return gemTags.Contains(type);
    }
}
