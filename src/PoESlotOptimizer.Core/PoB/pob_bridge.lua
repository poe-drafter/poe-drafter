-- Persistent in-process bridge between .NET 8 and Path of Building Community HeadlessWrapper.
-- Expects POB_SRC_DIR and POB_RUNTIME_DIR globals to be set before execution.
arg = arg or {}

package.path = POB_SRC_DIR .. "/?.lua;"
    .. POB_SRC_DIR .. "/?/init.lua;"
    .. POB_RUNTIME_DIR .. "/lua/?.lua;"
    .. POB_RUNTIME_DIR .. "/lua/?/init.lua;"
    .. package.path

package.cpath = POB_RUNTIME_DIR .. "/?.dll;" .. package.cpath

-- Silence noisy console output from PoB init, and prevent HeadlessWrapper from blocking on io.read()
local _orig_print = print
local _init_logs = {}
print = function(...)
    local args = { ... }
    for i = 1, #args do args[i] = tostring(args[i]) end
    table.insert(_init_logs, table.concat(args, "\t"))
end
local _orig_io_read = io.read
io.read = function(...) return "" end

dofile(POB_SRC_DIR .. "/HeadlessWrapper.lua")

io.read = _orig_io_read
print = _orig_print

if __mainObject__ and __mainObject__.promptMsg then
    error("PoB HeadlessWrapper startup error: " .. tostring(__mainObject__.promptMsg) .. "\nLogs: " .. table.concat(_init_logs, "\n"))
end

local dkjson = require("dkjson")

-- Ensure we have an active build initialized once
newBuild()

-- Seed-independent Timeless Jewel mode: Conqueror Keystones (Divine Flesh, Corrupted Soul,
-- Inner Conviction, The Traitor, Tempered by War) transform natively via PassiveSpec:ReplaceNode
-- with ZERO dependency on 50MB seed LUT .bin/.zip files (safe in trimmed portable/installer builds!).
if data and data.readLUT then
    data.readLUT = function() return {} end
end
ConPrintf = function() end

-- Pre-built baseline rare templates (standard 10c league-starter rare items for empty slots)
local BASELINE_RARES = {
    ["Helmet"] = [[Rarity: RARE
Baseline Rare Helmet
Royal Burgonet
+70 to maximum Life
+30% to Fire Resistance
+30% to Cold Resistance
]],
    ["Body Armour"] = [[Rarity: RARE
Baseline Rare Body
Astral Plate
Implicits: 1
+12% to all Elemental Resistances
+90 to maximum Life
+30% to Fire Resistance
+30% to Lightning Resistance
]],
    ["Gloves"] = [[Rarity: RARE
Baseline Rare Gloves
Titan Gauntlets
+65 to maximum Life
+30% to Cold Resistance
+30% to Lightning Resistance
10% increased Attack Speed
]],
    ["Boots"] = [[Rarity: RARE
Baseline Rare Boots
Titan Greaves
+65 to maximum Life
25% increased Movement Speed
+30% to Fire Resistance
+30% to Cold Resistance
]],
    ["Belt"] = [[Rarity: RARE
Baseline Rare Belt
Leather Belt
Implicits: 1
+40 to maximum Life
+70 to maximum Life
+30% to Fire Resistance
+30% to Lightning Resistance
]],
    ["Amulet"] = [[Rarity: RARE
Baseline Rare Amulet
Agate Amulet
Implicits: 1
+24 to Strength and Intelligence
+55 to maximum Life
+25% to Global Critical Strike Multiplier
+15% to all Elemental Resistances
]],
    ["Ring 1"] = [[Rarity: RARE
Baseline Rare Ring 1
Two-Stone Ring
Implicits: 1
+16% to Fire and Cold Resistances
+55 to maximum Life
+25% to Lightning Resistance
35% increased Mana Regeneration Rate
{crafted}Non-Channelling Skills have -7 to Total Mana Cost
]],
    ["Ring 2"] = [[Rarity: RARE
Baseline Rare Ring 2
Two-Stone Ring
Implicits: 1
+16% to Cold and Lightning Resistances
+55 to maximum Life
+25% to Fire Resistance
35% increased Mana Regeneration Rate
{crafted}Non-Channelling Skills have -7 to Total Mana Cost
]],
}

local BASELINE_WEAPONS = {
    ["Staff"] = [[Rarity: RARE
Baseline Map Warstaff
Judgement Staff
Quality: 20
Implicits: 1
+25% Chance to Block Attack Damage while wielding a Staff
175% increased Physical Damage
Adds 34 to 68 Physical Damage
20% increased Attack Speed
24% increased Critical Strike Chance
]],
    ["Bow"] = [[Rarity: RARE
Baseline Map Bow
Imperial Bow
Quality: 20
Implicits: 1
24% increased Elemental Damage with Attack Skills
175% increased Physical Damage
Adds 30 to 60 Physical Damage
16% increased Attack Speed
24% increased Critical Strike Chance
]],
    ["Two Handed Axe"] = [[Rarity: RARE
Baseline Map 2H Axe
Despot Axe
Quality: 20
175% increased Physical Damage
Adds 38 to 74 Physical Damage
18% increased Attack Speed
24% increased Critical Strike Chance
]],
    ["Two Handed Sword"] = [[Rarity: RARE
Baseline Map 2H Sword
Exquisite Blade
Quality: 20
Implicits: 1
+50% to Global Critical Strike Multiplier
175% increased Physical Damage
Adds 34 to 66 Physical Damage
18% increased Attack Speed
24% increased Critical Strike Chance
]],
    ["Two Handed Mace"] = [[Rarity: RARE
Baseline Map 2H Mace
Piledriver
Quality: 20
175% increased Physical Damage
Adds 38 to 74 Physical Damage
18% increased Attack Speed
24% increased Critical Strike Chance
]],
    ["One Handed Sword"] = [[Rarity: RARE
Baseline Map 1H Sword
Jewelled Foil
Quality: 20
Implicits: 1
+25% to Global Critical Strike Multiplier
175% increased Physical Damage
Adds 26 to 52 Physical Damage
20% increased Attack Speed
24% increased Critical Strike Chance
]],
    ["One Handed Axe"] = [[Rarity: RARE
Baseline Map 1H Axe
Siege Axe
Quality: 20
175% increased Physical Damage
Adds 26 to 52 Physical Damage
20% increased Attack Speed
24% increased Critical Strike Chance
]],
    ["Claw"] = [[Rarity: RARE
Baseline Map Claw
Imperial Claw
Quality: 20
Implicits: 1
+46 Life gained for each Enemy hit by Attacks
175% increased Physical Damage
Adds 24 to 48 Physical Damage
20% increased Attack Speed
24% increased Critical Strike Chance
]],
    ["Dagger"] = [[Rarity: RARE
Baseline Map Dagger
Ambusher
Quality: 20
Implicits: 1
30% increased Global Critical Strike Chance
175% increased Physical Damage
Adds 24 to 48 Physical Damage
20% increased Attack Speed
24% increased Critical Strike Chance
]],
    ["Wand"] = [[Rarity: RARE
Baseline Map Wand
Imbued Wand
Quality: 20
Implicits: 1
37% increased Spell Damage
85% increased Spell Damage
Adds 32 to 64 Physical Damage
16% increased Attack Speed
18% increased Cast Speed
24% increased Critical Strike Chance
]],
    ["Spell"] = [[Rarity: RARE
Baseline Map Caster Wand
Profane Wand
Implicits: 1
14% increased Cast Speed
90% increased Spell Damage
+1 to Level of all Spell Skill Gems
20% increased Cast Speed
+28% to Global Critical Strike Multiplier
]],
    ["Shield"] = [[Rarity: RARE
Baseline Map Shield
Titanium Spirit Shield
+75 to maximum Life
+25% to all Elemental Resistances
]],
    ["ArmourShield"] = [[Rarity: RARE
Baseline Map Armour Shield
Colossal Tower Shield
Quality: 20
110% increased Armour
+180 to Armour
+85 to maximum Life
+20% to all Elemental Resistances
]],
    ["Quiver"] = [[Rarity: RARE
Baseline Map Quiver
Broadhead Arrow Quiver
Implicits: 1
Adds 10 to 20 Physical Damage to Attacks
+65 to maximum Life
12% increased Attack Speed
+28% to Global Critical Strike Multiplier
]],
}

-- Generates realistic budget-tiered rare baseline weapons (Tier 0=Starter, 1=Map, 2=Mid Endgame, 3=High Endgame)
local TIER_ATTACK_MODS = {
    [0] = { inc = 125, fMin = 22, fMax = 44, aps = 12, crit = 18 },
    [1] = { inc = 175, fMin = 34, fMax = 68, aps = 18, crit = 24 },
    [2] = { inc = 230, fMin = 50, fMax = 98, aps = 24, crit = 30 },
    [3] = { inc = 285, fMin = 66, fMax = 132, aps = 29, crit = 36 },
}

local TIER_ELE_WEAPONS = {
    ["EleBow"] = {
        base = "Spine Bow", imp = "",
        [0] = { f1 = 42, f2 = 85, c1 = 38, c2 = 76, l1 = 10, l2 = 140, aps = 12, crit = 20 },
        [1] = { f1 = 68, f2 = 135, c1 = 60, c2 = 120, l1 = 16, l2 = 220, aps = 17, crit = 26 },
        [2] = { f1 = 98, f2 = 192, c1 = 88, c2 = 174, l1 = 24, l2 = 320, aps = 22, crit = 32 },
        [3] = { f1 = 132, f2 = 258, c1 = 118, c2 = 234, l1 = 32, l2 = 435, aps = 26, crit = 36 },
    },
    ["EleClaw"] = {
        base = "Imperial Claw", imp = "Implicits: 1\n+46 Life gained for each Enemy hit by Attacks\n",
        [0] = { f1 = 28, f2 = 58, c1 = 26, c2 = 52, l1 = 8, l2 = 105, aps = 14, crit = 20 },
        [1] = { f1 = 46, f2 = 92, c1 = 42, c2 = 84, l1 = 12, l2 = 165, aps = 19, crit = 26 },
        [2] = { f1 = 68, f2 = 135, c1 = 62, c2 = 122, l1 = 18, l2 = 240, aps = 24, crit = 32 },
        [3] = { f1 = 92, f2 = 182, c1 = 84, c2 = 166, l1 = 24, l2 = 325, aps = 27, crit = 36 },
    },
    ["EleSword"] = {
        base = "Jewelled Foil", imp = "Implicits: 1\n+25% to Global Critical Strike Multiplier\n",
        [0] = { f1 = 28, f2 = 58, c1 = 26, c2 = 52, l1 = 8, l2 = 105, aps = 14, crit = 20 },
        [1] = { f1 = 46, f2 = 92, c1 = 42, c2 = 84, l1 = 12, l2 = 165, aps = 19, crit = 26 },
        [2] = { f1 = 68, f2 = 135, c1 = 62, c2 = 122, l1 = 18, l2 = 240, aps = 24, crit = 32 },
        [3] = { f1 = 92, f2 = 182, c1 = 84, c2 = 166, l1 = 24, l2 = 325, aps = 27, crit = 36 },
    },
    ["EleWand"] = {
        base = "Imbued Wand", imp = "Implicits: 1\n37% increased Spell Damage\n",
        [0] = { f1 = 26, f2 = 54, c1 = 24, c2 = 48, l1 = 8, l2 = 100, aps = 13, crit = 20 },
        [1] = { f1 = 44, f2 = 88, c1 = 40, c2 = 80, l1 = 12, l2 = 160, aps = 18, crit = 26 },
        [2] = { f1 = 64, f2 = 128, c1 = 58, c2 = 116, l1 = 18, l2 = 230, aps = 22, crit = 32 },
        [3] = { f1 = 88, f2 = 175, c1 = 80, c2 = 160, l1 = 24, l2 = 310, aps = 26, crit = 36 },
    },
}

local function getTierBaselineQuiver(gearTier)
    local t = math.max(0, math.min(3, tonumber(gearTier) or 1))
    if t == 0 then
        return [[Rarity: RARE
Starter Quiver
Broadhead Arrow Quiver
Implicits: 1
Adds 10 to 20 Physical Damage to Attacks
+55 to maximum Life
10% increased Attack Speed
+22% to Global Critical Strike Multiplier
]]
    elseif t == 1 then
        return [[Rarity: RARE
Map Quiver
Broadhead Arrow Quiver
Implicits: 1
Adds 12 to 24 Physical Damage to Attacks
Adds 18 to 36 Cold Damage to Attacks
+65 to maximum Life
13% increased Attack Speed
+28% to Global Critical Strike Multiplier
28% increased Damage with Bow Skills
]]
    elseif t == 2 then
        return [[Rarity: RARE
Mid-Endgame Quiver
Broadhead Arrow Quiver
Implicits: 1
Adds 12 to 24 Physical Damage to Attacks
Bow Attacks fire an additional Arrow
Adds 24 to 48 Cold Damage to Attacks
+75 to maximum Life
15% increased Attack Speed
+34% to Global Critical Strike Multiplier
40% increased Damage with Bow Skills
]]
    else
        return [[Rarity: RARE
Endgame Quiver
Feathered Arrow Quiver
Implicits: 1
28% increased Projectile Speed
Bow Attacks fire an additional Arrow
Adds 30 to 60 Cold Damage to Attacks
+85 to maximum Life
16% increased Attack Speed
+38% to Global Critical Strike Multiplier
48% increased Damage with Bow Skills
]]
    end
end

local function getTierBaselineWeapon(weaponCategory, gearTier)
    local t = math.max(0, math.min(3, tonumber(gearTier) or 1))
    local eleSpec = TIER_ELE_WEAPONS[weaponCategory]
    if eleSpec then
        local m = eleSpec[t] or eleSpec[1]
        return string.format("Rarity: RARE\nTri-Ele %s (T%d)\n%s\nQuality: 20\n%sAdds %d to %d Fire Damage\nAdds %d to %d Cold Damage\nAdds %d to %d Lightning Damage\n%d%% increased Attack Speed\n%d%% increased Critical Strike Chance\n",
            weaponCategory, t + 1, eleSpec.base, eleSpec.imp, m.f1, m.f2, m.c1, m.c2, m.l1, m.l2, m.aps, m.crit)
    end
    if t == 1 then
        if weaponCategory == "ArmourShield" then return BASELINE_WEAPONS["One Handed Sword"] end
        return BASELINE_WEAPONS[weaponCategory or "Staff"] or BASELINE_WEAPONS["Staff"]
    end
    if weaponCategory == "Spell" then
        if t == 0 then
            return [[Rarity: RARE
Starter Caster Wand
Profane Wand
Implicits: 1
14% increased Cast Speed
70% increased Spell Damage
14% increased Cast Speed
+18% to Global Critical Strike Multiplier
]]
        elseif t == 2 then
            return [[Rarity: RARE
Mid-Endgame Caster Wand
Profane Wand
Implicits: 1
14% increased Cast Speed
115% increased Spell Damage
+1 to Level of all Spell Skill Gems
26% increased Cast Speed
+34% to Global Critical Strike Multiplier
60% increased Critical Strike Chance for Spells
]]
        else
            return [[Rarity: RARE
Endgame +2 Caster Wand
Profane Wand
Implicits: 1
14% increased Cast Speed
125% increased Spell Damage
+1 to Level of all Spell Skill Gems
+1 to Level of all Skill Gems
30% increased Cast Speed
+38% to Global Critical Strike Multiplier
]]
        end
    end

    local baseRaw = (weaponCategory == "ArmourShield" and BASELINE_WEAPONS["One Handed Sword"])
        or BASELINE_WEAPONS[weaponCategory or "Staff"] or BASELINE_WEAPONS["Staff"]
    local m = TIER_ATTACK_MODS[t] or TIER_ATTACK_MODS[1]
    local scaled = baseRaw
        :gsub("%d+%% increased Physical Damage", m.inc .. "%% increased Physical Damage")
        :gsub("Adds %d+ to %d+ Physical Damage", "Adds " .. m.fMin .. " to " .. m.fMax .. " Physical Damage")
        :gsub("%d+%% increased Attack Speed", m.aps .. "%% increased Attack Speed")
        :gsub("%d+%% increased Critical Strike Chance", m.crit .. "%% increased Critical Strike Chance")
    return scaled
end

local function getTierBaselineShield(weaponCategory, gearTier, solvedTree)
    if weaponCategory == "ArmourShield" then
        return BASELINE_WEAPONS["ArmourShield"]
    end
    local t = math.max(0, math.min(3, tonumber(gearTier) or 1))
    local defProf = (solvedTree and solvedTree.DefenseProfile) or ""
    if defProf == "CI_ES" then
        local incEs = (t >= 3) and 145 or ((t == 2) and 120 or ((t == 1) and 95 or 65))
        local flatEs = (t >= 3) and 115 or ((t == 2) and 95 or ((t == 1) and 75 or 50))
        local spellExtra = (weaponCategory == "Spell" and t >= 2) and "+1 to Level of all Spell Skill Gems\n65% increased Spell Damage\n" or ""
        return string.format("Rarity: RARE\nEndgame ES Spirit Shield\nTitanium Spirit Shield\nQuality: 20\n%d%% increased Energy Shield\n+%d to maximum Energy Shield\n+35 to Intelligence\n+22%% to all Elemental Resistances\n%s",
            incEs, flatEs, spellExtra)
    end
    if weaponCategory == "Spell" and t >= 1 then
        if t == 1 then
            return [[Rarity: RARE
Map Caster Shield
Titanium Spirit Shield
Quality: 20
75% increased Energy Shield
+65 to maximum Life
+25% to all Elemental Resistances
45% increased Spell Damage
45% increased Critical Strike Chance for Spells
]]
        elseif t == 2 then
            return [[Rarity: RARE
Mid-Endgame Caster Shield
Titanium Spirit Shield
Quality: 20
85% increased Energy Shield
+75 to maximum Life
+25% to all Elemental Resistances
+1 to Level of all Spell Skill Gems
55% increased Spell Damage
55% increased Critical Strike Chance for Spells
]]
        else
            return [[Rarity: RARE
Endgame Caster Shield
Titanium Spirit Shield
Quality: 20
110% increased Energy Shield
+80 to maximum Life
+25% to all Elemental Resistances
+1 to Level of all Spell Skill Gems
75% increased Spell Damage
70% increased Critical Strike Chance for Spells
]]
        end
    end
    return BASELINE_WEAPONS["Shield"]
end

-- Cache parsed Item objects by raw text for blazing-fast repeated evals!
local ITEM_CACHE = {}

local function getOrCreateItem(rawText, cachePrefix)
    local cacheKey = cachePrefix and (cachePrefix .. "|" .. rawText) or rawText
    local cached = ITEM_CACHE[cacheKey]
    if cached then
        return cached
    end
    local item = new("Item"):Item(rawText)
    if item and item.base then
        -- Normalise variant to the latest (Current) if variants exist
        if item.variantList and #item.variantList > 0 then
            item.variant = #item.variantList
            item:BuildAndParseRaw()
        end
        item:NormaliseQuality()
        item:BuildModList()
        ITEM_CACHE[cacheKey] = item
        return item
    end
    return nil
end

-- Automated Utility Flask templates (realistic single-prefix/suffix automated mapping flasks)
local AUTOMATED_FLASKS = {
    ["Life"] = [[Rarity: MAGIC
Seething Divine Life Flask of Staunching
Divine Life Flask
Quality: 20
66% reduced Amount Recovered
Instant Recovery
Grants Immunity to Bleeding for 4 seconds if used while Bleeding
Grants Immunity to Corrupted Blood for 4 seconds if used while affected by Corrupted Blood
]],
    ["Granite"] = [[Rarity: MAGIC
Granite Flask of the Armadillo
Granite Flask
Quality: 20
{crafted}Used when Charges reach full
50% increased Armour during Effect
]],
    ["Jade"] = [[Rarity: MAGIC
Jade Flask of the Impala
Jade Flask
Quality: 20
{crafted}Used when Charges reach full
50% increased Evasion Rating during Effect
]],
    ["Amethyst"] = [[Rarity: MAGIC
Amethyst Flask of the Owl
Amethyst Flask
Quality: 20
{crafted}Used when Charges reach full
52% reduced Effect of Curses on you during Effect
]],
    ["Quartz"] = [[Rarity: MAGIC
Quartz Flask of the Impala
Quartz Flask
Quality: 20
{crafted}Used when Charges reach full
45% increased Evasion Rating during Effect
]],
    ["Diamond"] = [[Rarity: MAGIC
Diamond Flask of Incision
Diamond Flask
Quality: 20
{crafted}Used when Charges reach full
50% increased Critical Strike Chance during Effect
]],
    ["Silver"] = [[Rarity: MAGIC
Silver Flask of the Cheetah
Silver Flask
Quality: 20
{crafted}Used when Charges reach full
12% increased Movement Speed during Effect
]],
    ["Basalt"] = [[Rarity: MAGIC
Basalt Flask of the Armadillo
Basalt Flask
Quality: 20
{crafted}Used when Charges reach full
48% increased Armour during Effect
]],
    ["Bismuth"] = [[Rarity: MAGIC
Bismuth Flask of the Rainbow
Bismuth Flask
Quality: 20
{crafted}Used when Charges reach full
+18% to all Elemental Resistances during Effect
]],
    ["BottledFaith"] = [[Rarity: UNIQUE
Bottled Faith
Sulphur Flask
Quality: 20
Implicits: 0
Creates Consecrated Ground on Use
200% increased Duration
Consecrated Ground created by this Flask has Tripled Radius
Consecrated Ground created during Effect applies 10% increased Damage taken to Enemies
+1.5% to Critical Strike Chance against Enemies on Consecrated Ground during Effect
]],
    ["DyingSun"] = [[Rarity: UNIQUE
Dying Sun
Ruby Flask
Quality: 20
Implicits: 0
20% increased Area of Effect during Effect
Skills fire 2 additional Projectiles during Effect
]],
    ["TasteOfHate"] = [[Rarity: UNIQUE
Taste of Hate
Sapphire Flask
Quality: 20
Implicits: 0
15% of Physical Damage from Hits taken as Cold Damage during Effect
Gain 15% of Physical Damage as Extra Cold Damage during Effect
]],
    ["AtzirisPromise"] = [[Rarity: UNIQUE
Atziri's Promise
Amethyst Flask
Quality: 20
Implicits: 0
Gain 8% of Physical Damage as Extra Chaos Damage during Effect
Gain 8% of Elemental Damage as Extra Chaos Damage during Effect
2% of Chaos Damage Leeched as Life during Effect
]],
    ["PrismaticTincture"] = [[Rarity: MAGIC
Prismatic Tincture of Penetration
Prismatic Tincture
Quality: 20
Implicits: 1
100% increased Elemental Damage with Attack Weapons
Damage Penetrates 12% Elemental Resistances with Attack Weapons
]],
}

-- Adaptive baseline rare generator (supports CI Pure ES 3.30 bases, Eva/ES + Suppression Necrotic Armour,
-- Armour/ES, Armour, Eldritch Implicits, Amulet Anoints, and Coupled Subspace stat-stacking suffixes!)
local ADAPTIVE_RARE_CACHE = {}

local function getAdaptiveBaselineRareInner(slotName, gearTier, solvedTree)
    local t = math.max(0, math.min(3, tonumber(gearTier) or 1))
    local defProf = (solvedTree and solvedTree.DefenseProfile) or "Armour"
    local anoint = (solvedTree and solvedTree.AnointNotable) or ""
    local axis = (solvedTree and solvedTree.ScalingAxis) or ""

    local baseRaw = BASELINE_RARES[slotName]
    if not baseRaw then return nil end

    if not solvedTree then
        return baseRaw
    end

    local isCI = (defProf == "CI_ES")
    local isLowLife = (defProf == "LowLife_ES")
    local isWard = (defProf == "Ward")
    local isEva = (defProf == "Evasion" or defProf == "EvasionES")
    local isEs = (defProf == "ArmourES" or defProf == "EvasionES" or isCI or isLowLife)
    local isDivineFlesh = solvedTree and solvedTree.TimelessJewelName and solvedTree.TimelessJewelName:find("Divine Flesh", 1, true) ~= nil
    local lifeBonus = (t >= 3) and 25 or ((t >= 2) and 15 or ((t == 0) and -10 or 0))
    local chaosRes = isCI and 0 or (isDivineFlesh and 30 or ((t >= 2) and 26 or ((t >= 1) and 19 or 0)))
    local suppress = (t >= 3) and 14 or ((t >= 2) and 13 or ((t >= 1) and 11 or 8))
    local bodySuppress = (t >= 3) and 20 or ((t >= 2) and 18 or ((t >= 1) and 15 or 11))

    local function attrLine()
        if axis == "Str" then return (t >= 3 and "+55 to Strength\n" or "+46 to Strength\n")
        elseif axis == "Dex" then return (t >= 3 and "+55 to Dexterity\n" or "+46 to Dexterity\n")
        elseif axis == "Int" or isCI or isLowLife then return (t >= 3 and "+54 to Intelligence\n" or "+42 to Intelligence\n")
        elseif axis == "Omni" then return "+28 to all Attributes\n+42 to Strength\n"
        elseif axis == "Mana" then return (t >= 3 and "+85 to maximum Mana\n+42 to Intelligence\n" or "+65 to maximum Mana\n")
        end
        return ""
    end

    local function buildEldritchBlock(baseNaturalImp)
        local customList = solvedTree and solvedTree.EldritchImplicitsBySlot and solvedTree.EldritchImplicitsBySlot[slotName]
        if customList and #customList > 0 then
            return string.format("Implicits: %d\n%s\n", #customList, table.concat(customList, "\n"))
        end
        return baseNaturalImp or ""
    end

    -- Expedition Runic Ward Bases (Runic Crown / Runic Gauntlets / Runic Sabatons)
    if isWard then
        local wardPct = (t >= 3) and 115 or ((t == 2) and 95 or ((t == 1) and 75 or 55))
        local flatWard = (t >= 3) and 85 or ((t == 2) and 68 or ((t == 1) and 52 or 36))
        if slotName == "Helmet" then
            return string.format("Rarity: RARE\nBaseline Rare Ward Helmet\nRunic Crown\nQuality: 20\n%d%% increased Ward\n+%d to Ward\n+%d to maximum Life\n+30%% to Fire Resistance\n+30%% to Cold Resistance\n%s",
                wardPct, flatWard, 72 + lifeBonus, attrLine())
        elseif slotName == "Gloves" then
            return string.format("Rarity: RARE\nBaseline Rare Ward Gloves\nRunic Gauntlets\nQuality: 20\n%d%% increased Ward\n+%d to Ward\n+%d to maximum Life\n+30%% to Cold Resistance\n+30%% to Lightning Resistance\n%s",
                wardPct, math.floor(flatWard * 0.8), 68 + lifeBonus, attrLine())
        elseif slotName == "Boots" then
            return string.format("Rarity: RARE\nBaseline Rare Ward Boots\nRunic Sabatons\nQuality: 20\n%d%% increased Ward\n+%d to Ward\n+%d to maximum Life\n30%% increased Movement Speed\n+30%% to Fire Resistance\n+30%% to Cold Resistance\n%s",
                wardPct, math.floor(flatWard * 0.8), 68 + lifeBonus, attrLine())
        end
    end

    -- Pure CI / Low-Life Energy Shield 3.30 Endgame Bases (Twilight Regalia / Necrotic Armour for Trickster Escape Artist!)
    if isCI or isLowLife then
        local esPct = (t >= 3) and 145 or ((t == 2) and 120 or ((t == 1) and 95 or 65))
        local isTrickster = solvedTree and solvedTree.AscendancyName == "Trickster"
        if slotName == "Body Armour" then
            if isTrickster then
                local flatEs = (t >= 3) and 115 or ((t == 2) and 92 or ((t == 1) and 70 or 45))
                local flatEva = (t >= 3) and 480 or ((t == 2) and 380 or ((t == 1) and 280 or 180))
                local imp = buildEldritchBlock("")
                return string.format("Rarity: RARE\nCI Trickster Necrotic Armour\nNecrotic Armour\nQuality: 20\n%s%d%% increased Evasion and Energy Shield\n+%d to Evasion Rating\n+%d to maximum Energy Shield\n+%d%% chance to Suppress Spell Damage\n+35%% to Fire Resistance\n+35%% to Lightning Resistance\n%s",
                    imp, esPct, flatEva, flatEs, bodySuppress, attrLine())
            end
            local flatEs = (t >= 3) and 155 or ((t == 2) and 125 or ((t == 1) and 95 or 60))
            local imp = buildEldritchBlock("")
            return string.format("Rarity: RARE\nCI Energy Shield Regalia\nTwilight Regalia\nQuality: 20\n%s%d%% increased Energy Shield\n+%d to maximum Energy Shield\n+35%% to Fire Resistance\n+35%% to Lightning Resistance\n%s",
                imp, esPct, flatEs, attrLine())
        elseif slotName == "Helmet" then
            local flatEs = (t >= 3) and 95 or ((t == 2) and 78 or ((t == 1) and 60 or 38))
            local imp = buildEldritchBlock("")
            return string.format("Rarity: RARE\nCI Energy Shield Circlet\nLich's Circlet\nQuality: 20\n%s%d%% increased Energy Shield\n+%d to maximum Energy Shield\n+32%% to Fire Resistance\n+32%% to Cold Resistance\n%s",
                imp, esPct, flatEs, attrLine())
        elseif slotName == "Gloves" then
            local flatEs = (t >= 3) and 62 or ((t == 2) and 50 or ((t == 1) and 38 or 24))
            local imp = buildEldritchBlock("")
            local suppLine = isTrickster and string.format("+%d%% chance to Suppress Spell Damage\n", suppress) or ""
            return string.format("Rarity: RARE\nCI Energy Shield Gloves\n%s\nQuality: 20\n%s%d%% increased %s\n+%d to maximum Energy Shield\n14%% increased Attack Speed\n+30%% to Cold Resistance\n+30%% to Lightning Resistance\n%s%s",
                isTrickster and "Phantom Mitts" or "Warlock Gloves", imp, esPct, isTrickster and "Evasion and Energy Shield" or "Energy Shield", flatEs, suppLine, attrLine())
        elseif slotName == "Boots" then
            local flatEs = (t >= 3) and 62 or ((t == 2) and 50 or ((t == 1) and 38 or 24))
            local imp = buildEldritchBlock("")
            local suppLine = isTrickster and string.format("+%d%% chance to Suppress Spell Damage\n", suppress) or ""
            return string.format("Rarity: RARE\nCI Energy Shield Boots\n%s\nQuality: 20\n%s%d%% increased %s\n+%d to maximum Energy Shield\n30%% increased Movement Speed\n+32%% to Fire Resistance\n+32%% to Cold Resistance\n%s%s",
                isTrickster and "Phantom Boots" or "Warlock Boots", imp, esPct, isTrickster and "Evasion and Energy Shield" or "Energy Shield", flatEs, suppLine, attrLine())
        elseif slotName == "Belt" then
            local flatEs = (t >= 3) and 55 or ((t == 2) and 45 or ((t == 1) and 35 or 22))
            local incEsBelt = (t >= 2) and "16% increased maximum Energy Shield\n" or ""
            return string.format("Rarity: RARE\nCI Crystal Belt\nCrystal Belt\nQuality: 20\nImplicits: 1\n+80 to maximum Energy Shield\n+%d to maximum Energy Shield\n%s+32%% to Fire Resistance\n+32%% to Lightning Resistance\n%s",
                flatEs, incEsBelt, attrLine())
        elseif slotName == "Amulet" then
            local extra = attrLine()
            if t >= 2 then extra = extra .. "+1 to Level of all Skill Gems\n16% increased maximum Energy Shield\n" end
            if anoint ~= "" then extra = extra .. "Allocates " .. anoint .. "\n" end
            return string.format("Rarity: RARE\nCI Rare Amulet\nTurquoise Amulet\nImplicits: 1\n+24 to Dexterity and Intelligence\n+48 to maximum Energy Shield\n+30%% to Global Critical Strike Multiplier\n+18%% to all Elemental Resistances\n%s",
                extra)
        elseif slotName == "Ring 1" or slotName == "Ring 2" then
            local resA = (slotName == "Ring 1") and "Fire and Cold" or "Cold and Lightning"
            local resB = (slotName == "Ring 1") and "Lightning" or "Fire"
            return string.format("Rarity: RARE\nCI Rare %s\nMoonstone Ring\nImplicits: 1\n+25 to maximum Energy Shield\n+42 to maximum Energy Shield\n+28%% to %s Resistance\n+16%% to %s Resistances\n35%% increased Mana Regeneration Rate\n{crafted}Non-Channelling Skills have -7 to Total Mana Cost\n%s",
                slotName, resB, resA, attrLine())
        end
    end

    if slotName == "Helmet" then
        local baseType = isEva and (isEs and "Torturer's Mask" or "Lion Pelt") or (isEs and "Praetor Crown" or "Royal Burgonet")
        local defLine = isEva and (isEs and "110% increased Evasion and Energy Shield\n+45 to maximum Energy Shield\n" or "105% increased Evasion Rating\n")
            or (isEs and "105% increased Armour and Energy Shield\n+40 to maximum Energy Shield\n" or "105% increased Armour\n")
        local imp = buildEldritchBlock("")
        local extra = ""
        if isEva then extra = extra .. string.format("+%d%% chance to Suppress Spell Damage\n", suppress) end
        if t >= 1 then extra = extra .. "{crafted}6% of Physical Damage from Hits taken as Fire Damage\n" end
        if chaosRes > 0 then extra = extra .. string.format("+%d%% to Chaos Resistance\n", chaosRes) end
        return string.format("Rarity: RARE\nBaseline Rare Helmet\n%s\nQuality: 20\n%s%s+%d to maximum Life\n+30%% to Fire Resistance\n+30%% to Cold Resistance\n%s%s",
            baseType, imp, defLine, 74 + lifeBonus, extra, attrLine())
    elseif slotName == "Body Armour" then
        local baseType = isEva and (isEs and "Necrotic Armour" or "Assassin's Garb") or (isEs and "Sacred Chainmail" or "Astral Plate")
        local naturalImp = (baseType == "Astral Plate") and "Implicits: 1\n+12% to all Elemental Resistances\n" or ""
        local imp = buildEldritchBlock(naturalImp)
        local defLine = isEva and (isEs and "125% increased Evasion and Energy Shield\n+95 to maximum Energy Shield\n" or "115% increased Evasion Rating\n")
            or (isEs and "115% increased Armour and Energy Shield\n+80 to maximum Energy Shield\n" or "115% increased Armour\n")
        local extra = isEva and string.format("+%d%% chance to Suppress Spell Damage\n", bodySuppress) or ""
        if chaosRes > 0 then extra = extra .. string.format("+%d%% to Chaos Resistance\n", chaosRes) end
        return string.format("Rarity: RARE\nBaseline Rare Body\n%s\nQuality: 20\n%s%s+%d to maximum Life\n+30%% to Fire Resistance\n+30%% to Lightning Resistance\n%s",
            baseType, imp, defLine, 98 + lifeBonus, extra)
    elseif slotName == "Gloves" then
        local baseType = isEva and (isEs and "Phantom Mitts" or "Slink Gloves") or (isEs and "Paladin Gloves" or "Titan Gauntlets")
        local defLine = isEva and (isEs and "100% increased Evasion and Energy Shield\n+35 to maximum Energy Shield\n" or "95% increased Evasion Rating\n")
            or (isEs and "95% increased Armour and Energy Shield\n+30 to maximum Energy Shield\n" or "95% increased Armour\n")
        local imp = buildEldritchBlock("")
        local extra = isEva and string.format("+%d%% chance to Suppress Spell Damage\n", suppress) or ""
        return string.format("Rarity: RARE\nBaseline Rare Gloves\n%s\nQuality: 20\n%s%s+%d to maximum Life\n+30%% to Cold Resistance\n+30%% to Lightning Resistance\n13%% increased Attack Speed\n%s%s",
            baseType, imp, defLine, 70 + lifeBonus, extra, attrLine())
    elseif slotName == "Boots" then
        local baseType = isEva and (isEs and "Phantom Boots" or "Slink Boots") or (isEs and "Paladin Boots" or "Titan Greaves")
        local defLine = isEva and (isEs and "100% increased Evasion and Energy Shield\n+35 to maximum Energy Shield\n" or "95% increased Evasion Rating\n")
            or (isEs and "95% increased Armour and Energy Shield\n+30 to maximum Energy Shield\n" or "95% increased Armour\n")
        local imp = buildEldritchBlock("")
        local extra = isEva and string.format("+%d%% chance to Suppress Spell Damage\n", suppress) or ""
        if chaosRes > 0 then extra = extra .. string.format("+%d%% to Chaos Resistance\n", chaosRes) end
        return string.format("Rarity: RARE\nBaseline Rare Boots\n%s\nQuality: 20\n%s%s+%d to maximum Life\n30%% increased Movement Speed\n+30%% to Fire Resistance\n+30%% to Cold Resistance\n%s",
            baseType, imp, defLine, 70 + lifeBonus, extra)
    elseif slotName == "Belt" then
        local extra = (chaosRes > 0 and string.format("+%d%% to Chaos Resistance\n", chaosRes) or "") .. attrLine()
        return string.format("Rarity: RARE\nBaseline Rare Belt\nLeather Belt\nImplicits: 1\n+40 to maximum Life\n+%d to maximum Life\n+30%% to Fire Resistance\n+30%% to Lightning Resistance\n%s",
            76 + lifeBonus, extra)
    elseif slotName == "Amulet" then
        local extra = attrLine()
        if t >= 2 then extra = extra .. "+1 to Level of all Skill Gems\n" end
        if anoint ~= "" then extra = extra .. "Allocates " .. anoint .. "\n" end
        return string.format("Rarity: RARE\nBaseline Rare Amulet\nAgate Amulet\nImplicits: 1\n+24 to Strength and Intelligence\n+%d to maximum Life\n+30%% to Global Critical Strike Multiplier\n+18%% to all Elemental Resistances\n%s",
            62 + lifeBonus, extra)
    elseif slotName == "Ring 1" or slotName == "Ring 2" then
        local resA = (slotName == "Ring 1") and "Fire and Cold" or "Cold and Lightning"
        local resB = (slotName == "Ring 1") and "Lightning" or "Fire"
        local extra = attrLine()
        if isDivineFlesh then extra = extra .. "+28% to Chaos Resistance\n" end
        return string.format("Rarity: RARE\nBaseline Rare %s\nTwo-Stone Ring\nImplicits: 1\n+16%% to %s Resistances\n+%d to maximum Life\n+25%% to %s Resistance\n35%% increased Mana Regeneration Rate\n{crafted}Non-Channelling Skills have -7 to Total Mana Cost\n%s",
            slotName, resA, 60 + lifeBonus, resB, extra)
    end
    return baseRaw
end

local function getAdaptiveBaselineRare(slotName, gearTier, solvedTree)
    if not solvedTree then return BASELINE_RARES[slotName] end
    local isDf = (solvedTree.TimelessJewelName and solvedTree.TimelessJewelName:find("Divine Flesh", 1, true) ~= nil) and "1" or "0"
    local isTr = (solvedTree.AscendancyName == "Trickster") and "1" or "0"
    local eldList = solvedTree.EldritchImplicitsBySlot and solvedTree.EldritchImplicitsBySlot[slotName]
    local eldKey = (eldList and #eldList > 0) and table.concat(eldList, "+") or ""
    local key = slotName .. "|" .. tostring(gearTier or 1) .. "|" .. tostring(solvedTree.DefenseProfile or "Armour")
        .. "|" .. tostring(solvedTree.ScalingAxis or "") .. "|" .. (slotName == "Amulet" and tostring(solvedTree.AnointNotable or "") or "")
        .. "|" .. isDf .. "|" .. isTr .. "|" .. eldKey
    local cached = ADAPTIVE_RARE_CACHE[key]
    if cached ~= nil then return cached end
    local res = getAdaptiveBaselineRareInner(slotName, gearTier, solvedTree)
    ADAPTIVE_RARE_CACHE[key] = res
    return res
end

local function detectSynergyTags(modLines)
    local tags = {}
    local seen = {}
    local function add(t)
        if not seen[t] then seen[t] = true; table.insert(tags, t) end
    end
    for _, line in ipairs(modLines) do
        local l = line:lower()
        if l:find("converted to") then add("Conversion") end
        if l:find("as extra") then add("GainAsExtra") end
        if l:find("per endurance") or l:find("maximum endurance") then add("EnduranceCharge") end
        if l:find("per frenzy") or l:find("maximum frenzy") then add("FrenzyCharge") end
        if l:find("per power") or l:find("maximum power") then add("PowerCharge") end
        if l:find("per %d+ strength") then add("StrStack") end
        if l:find("per %d+ dexterity") then add("DexStack") end
        if l:find("per %d+ intelligence") then add("IntStack") end
        if l:find("omniscience") then add("OmniStack") end
        if l:find("per %d+ maximum mana") or l:find("mana spent recently") or l:find("of maximum mana") then add("ManaStack") end
        if l:find("per %d+ armour") or l:find("armour also applies") then add("ArmourStack") end
        if (l:find("maximum energy shield") and (l:find("damage") or l:find("added"))) or l:find("energy shield instead") then add("EsToDmg") end
        if l:find("double damage") then add("DoubleDamage") end
        if l:find("trigger level") or l:find("on critical strike") or l:find("triggered") then add("TriggerSynergy") end
        if l:find("impale") then add("Impale") end
        if l:find("penetrates") or l:find("exposure") or l:find("additional curse") then add("ResPen") end
        if l:find("hex") or l:find("curse") then add("CurseSynergy") end
        if l:find("when you block") or l:find("chance to block") then add("BlockSynergy") end
        if l:find("to level of") and l:find("skill gems") then add("GemLevels") end
        if l:find("low life") or l:find("full life") then add("LifeThreshold") end
        if l:find("rage") or l:find("fortif") then add("RageFortify") end
        if l:find("charge instead of") then add("AltCharges") end
        if l:find("additional projectile") then add("ExtraProj") end
    end
    return tags
end

local function mapBaseTypeToSlot(baseType, baseInfo)
    if not baseInfo or not baseInfo.type then return nil, false, "" end
    local t = baseInfo.type
    local twoHand = (baseInfo.weapon and baseInfo.tags and (baseInfo.tags.two_hand_weapon or baseInfo.tags.twohand)) and true or false
    if t == "Helmet" then return "Helmet", false, t end
    if t == "Body Armour" then return "Body Armour", false, t end
    if t == "Gloves" then return "Gloves", false, t end
    if t == "Boots" then return "Boots", false, t end
    if t == "Belt" then return "Belt", false, t end
    if t == "Amulet" then return "Amulet", false, t end
    if t == "Ring" then return "Ring 1", false, t end
    if t == "Shield" or t == "Quiver" then return "Weapon 2", false, t end
    if baseInfo.weapon then return "Weapon 1", twoHand, t end
    return nil, false, t
end

local UNIQUE_CATALOG_BY_NAME = {}
local UNIQUE_CATALOG_INDEXED = false

local function getUniqueCatalogInfo(uniqueName)
    if not uniqueName or uniqueName == "" then return nil end
    local low = uniqueName:lower()
    if UNIQUE_CATALOG_BY_NAME[low] then return UNIQUE_CATALOG_BY_NAME[low] end
    if not UNIQUE_CATALOG_INDEXED and data and data.uniques then
        UNIQUE_CATALOG_INDEXED = true
        for category, list in pairs(data.uniques) do
            if type(list) == "table" and category ~= "flask" and category ~= "jewel" and category ~= "tincture" and category ~= "graft" and category ~= "fishing" then
                for _, raw in ipairs(list) do
                    if type(raw) == "string" then
                        local title = raw:match("^([^\r\n]+)")
                        if title and not UNIQUE_CATALOG_BY_NAME[title:lower()] then
                            local fullRaw = "Rarity: UNIQUE\n" .. raw
                            local item = getOrCreateItem(fullRaw)
                            if item and item.title and item.baseName then
                                local slotName = mapBaseTypeToSlot(item.baseName, item.base)
                                if slotName then
                                    UNIQUE_CATALOG_BY_NAME[item.title:lower()] = { raw = fullRaw, slot = slotName, name = item.title }
                                end
                            end
                        end
                    end
                end
            end
        end
    end
    return UNIQUE_CATALOG_BY_NAME[low]
end

local function isDisallowedSupportGem(gem, ge)
    if not gem or not ge or not ge.support or ge.legacy then return true end
    local gt = gem.tags or {}
    local st = ge.skillTypes or {}
    -- Exclude delivery-converting proxy supports (Spell Totem, Trap Support, Mine Support, Trigger/Cast*, Minion, Aura/Blessing/Vaal)
    -- while ALLOWING pure modifier supports that only link to already-native Trap/Mine/Totem/Slam skills
    -- (e.g. Trap and Mine Damage, Charged Traps/Mines, Cluster Traps, Swift Assembly, Minefield, Multiple Totems, Focused Ballista, Overexertion)!
    if gt.trigger or gt.vaal or gt.blessing or gt.aura then
        return true
    end
    if st[SkillType.Triggered] or st[SkillType.InbuiltTrigger] then
        return true
    end
    -- Note: PoB stores ge.addSkillTypes as an ARRAY of SkillType ints, not a hash set!
    if ge.addSkillTypes then
        for _, t in ipairs(ge.addSkillTypes) do
            if t == SkillType.Triggered or t == SkillType.Minion
                or t == SkillType.SummonsTotem or t == SkillType.Trapped or t == SkillType.RemoteMined then
                return true
            end
        end
    end
    -- Exclude Warcry-only supports (Urgent Orders, Blessed Call, Corrupting Cry) while keeping Slam/Attack supports like Overexertion
    if gt.warcry and ge.requireSkillTypes then
        local reqsWarcryOnly = false
        for _, rt in ipairs(ge.requireSkillTypes) do
            if rt == SkillType.Warcry then reqsWarcryOnly = true end
            if rt == SkillType.Attack or rt == SkillType.Melee or rt == SkillType.Slam then reqsWarcryOnly = false; break end
        end
        if reqsWarcryOnly then return true end
    end
    return false
end

local function handleCatalog()
    local activeSkills = {}
    local supportGems = {}
    local allGemNames = {}
    local uniques = {}

    local seenSkill = {}
    local seenSupport = {}
    local seenAnyGem = {}

    for gemId, gem in pairs(data.gems) do
        local ge = gem.grantedEffect
        if ge and gem.name and not gem.name:find("^Vaal ") then
            if not seenAnyGem[gem.name] then
                seenAnyGem[gem.name] = true
                table.insert(allGemNames, gem.name)
            end
            local color = ge.color or 1
            if ge.support then
                if not seenSupport[gem.name] and not isDisallowedSupportGem(gem, ge) then
                    seenSupport[gem.name] = true
                    local isAwakened = gem.name:find("^Awakened ") ~= nil or ge.plusVersionOf ~= nil
                    local isExceptional = (gem.tags and gem.tags.exceptional == true) or false
                    table.insert(supportGems, {
                        GemId = gemId,
                        Name = gem.name,
                        GrantedEffectId = gem.grantedEffectId or "",
                        Color = color,
                        IsAwakened = isAwakened,
                        IsExceptional = isExceptional,
                        PlusVersionOf = ge.plusVersionOf,
                        Tags = {}
                    })
                end
            else
                local st = ge.skillTypes or {}
                local isAttack = st[SkillType.Attack] == true
                local isSpell = st[SkillType.Spell] == true
                local isDamage = st[SkillType.Damage] == true or isAttack or st[SkillType.DamageOverTime] == true or st[SkillType.CausesBurning] == true
                local isAura = st[SkillType.Aura] == true
                local isPureBuffAura = isAura and not isDamage
                local isCurse = st[SkillType.Curse] == true or st[SkillType.AppliesCurse] == true
                local isGuard = st[SkillType.Guard] == true
                local isWarcry = st[SkillType.Warcry] == true
                local isMinion = st[SkillType.Minion] == true and not isAttack
                local isDamagingMinion = isMinion and (st[SkillType.CreatesMinion] == true or (type(ge.minionList) == "table" and #ge.minionList > 0))
                local isTravel = st[SkillType.Travel] == true and not isDamage and not isDamagingMinion
                local isRetal = (SkillType.Retaliation and st[SkillType.Retaliation] == true) or false

                if (isAttack or isSpell) and (isDamage or isDamagingMinion) and not isPureBuffAura and not isCurse and not isGuard and not isWarcry and not isTravel and not seenSkill[gem.name] then
                    seenSkill[gem.name] = true
                    local weapons = {}
                    if ge.weaponTypes then
                        for wname, ok in pairs(ge.weaponTypes) do
                            if ok then table.insert(weapons, wname) end
                        end
                    end
                    local tagList = {}
                    if isAttack then table.insert(tagList, "Attack") end
                    if isSpell then table.insert(tagList, "Spell") end
                    if st[SkillType.Melee] then table.insert(tagList, "Melee") end
                    if st[SkillType.Projectile] then table.insert(tagList, "Projectile") end
                    if st[SkillType.Area] then table.insert(tagList, "Area") end
                    if st[SkillType.DamageOverTime] then table.insert(tagList, "DoT") end
                    if st[SkillType.Physical] then table.insert(tagList, "Physical") end
                    if st[SkillType.Fire] then table.insert(tagList, "Fire") end
                    if st[SkillType.Cold] then table.insert(tagList, "Cold") end
                    if st[SkillType.Lightning] then table.insert(tagList, "Lightning") end
                    if st[SkillType.Chaos] then table.insert(tagList, "Chaos") end
                    if st[SkillType.Channel] then table.insert(tagList, "Channel") end
                    if st[SkillType.Brand] then table.insert(tagList, "Brand") end
                    if st[SkillType.Slam] then table.insert(tagList, "Slam") end
                    if st[SkillType.DestroysCorpse] then table.insert(tagList, "DestroysCorpse") end
                    if st[SkillType.Triggerable] then table.insert(tagList, "Triggerable") end
                    if st[SkillType.DisallowTriggerSupports] or st[SkillType.InbuiltTrigger] then table.insert(tagList, "NoTrigger") end
                    if isRetal then table.insert(tagList, "Retaliation") end

                    table.insert(activeSkills, {
                        GemId = gemId,
                        Name = gem.name,
                        GrantedEffectId = gem.grantedEffectId or "",
                        Color = color,
                        IsAttack = isAttack,
                        IsSpell = isSpell,
                        IsMelee = st[SkillType.Melee] == true,
                        IsProjectile = st[SkillType.Projectile] == true,
                        IsArea = st[SkillType.Area] == true,
                        IsMinion = isMinion,
                        IsDoT = st[SkillType.DamageOverTime] == true,
                        IsRetaliation = isRetal,
                        GrantedByUniqueName = "",
                        GrantedBySlot = "",
                        GrantedSkillId = "",
                        GrantedSkillLevel = 0,
                        AllowedWeaponTypes = weapons,
                        Tags = tagList
                    })
                end
            end
        end
    end

    -- Export all uniques from PoB's data.uniques tables + discover first-class item-granted damaging skills
    -- directly from PoB's own item.grantedSkills (Death's Oath -> Death Aura, The Whispering Ice -> Icestorm, etc.)!
    local SOCKETABLE_SLOTS = {
        ["Body Armour"] = true, ["Weapon 1"] = true, ["Weapon 2"] = true,
        ["Helmet"] = true, ["Gloves"] = true, ["Boots"] = true
    }
    local seenUnique = {}
    if data.uniques then
        for category, list in pairs(data.uniques) do
            if type(list) == "table" and category ~= "flask" and category ~= "jewel" and category ~= "tincture" and category ~= "graft" and category ~= "fishing" then
                for _, raw in ipairs(list) do
                    if type(raw) == "string" then
                        local fullRaw = "Rarity: UNIQUE\n" .. raw
                        local item = getOrCreateItem(fullRaw)
                        if item and item.title and item.baseName and not seenUnique[item.title] then
                            local slotName, twoHand, itemClass = mapBaseTypeToSlot(item.baseName, item.base)
                            if slotName then
                                seenUnique[item.title] = true
                                UNIQUE_CATALOG_BY_NAME[item.title:lower()] = { raw = fullRaw, slot = slotName, name = item.title }
                                local modLines = {}
                                if item.explicitModLines then
                                    for _, ml in ipairs(item.explicitModLines) do
                                        if ml.line then table.insert(modLines, ml.line) end
                                    end
                                end
                                local req = item.requirements or {}
                                table.insert(uniques, {
                                    Name = item.title,
                                    BaseType = item.baseName,
                                    ItemClass = itemClass,
                                    SlotName = slotName,
                                    IsTwoHanded = twoHand,
                                    ReqStr = tonumber(req.str) or 0,
                                    ReqDex = tonumber(req.dex) or 0,
                                    ReqInt = tonumber(req.int) or 0,
                                    RawText = fullRaw,
                                    ModLines = modLines,
                                    SynergyTags = detectSynergyTags(modLines)
                                })

                                -- First-class item-granted skills (data-driven from PoB's item.grantedSkills!)
                                if SOCKETABLE_SLOTS[slotName] and item.grantedSkills and #item.grantedSkills > 0 then
                                    for _, gs in ipairs(item.grantedSkills) do
                                        local sid = gs.skillId
                                        local ge = sid and data.skills and data.skills[sid]
                                        if ge and ge.name and not gs.noSupports and not ge.support then
                                            local st = ge.skillTypes or {}
                                            local isAtk = st[SkillType.Attack] == true
                                            local isSp = st[SkillType.Spell] == true or st[SkillType.AuraAffectsEnemies] == true
                                            local isDmg = st[SkillType.Damage] == true or isAtk or st[SkillType.DamageOverTime] == true or st[SkillType.CausesBurning] == true
                                            local isMin = st[SkillType.Minion] == true and not isAtk
                                            local isCur = st[SkillType.Curse] == true or st[SkillType.AppliesCurse] == true
                                            local isGrd = st[SkillType.Guard] == true
                                            local isWc = st[SkillType.Warcry] == true
                                            local isTrv = st[SkillType.Travel] == true and not isDmg
                                            local dispName = ge.name .. " [" .. item.title .. "]"
                                            if isDmg and (isAtk or isSp) and not isMin and not isCur and not isGrd and not isWc and not isTrv and not seenSkill[dispName] then
                                                seenSkill[dispName] = true
                                                local weapons = {}
                                                if ge.weaponTypes then
                                                    for wname, okW in pairs(ge.weaponTypes) do
                                                        if okW then table.insert(weapons, wname) end
                                                    end
                                                end
                                                local tagList = { "ItemGranted" }
                                                if isAtk then table.insert(tagList, "Attack") end
                                                if isSp then table.insert(tagList, "Spell") end
                                                if st[SkillType.Melee] then table.insert(tagList, "Melee") end
                                                if st[SkillType.Projectile] then table.insert(tagList, "Projectile") end
                                                if st[SkillType.Area] then table.insert(tagList, "Area") end
                                                if st[SkillType.DamageOverTime] then table.insert(tagList, "DoT") end
                                                if st[SkillType.Physical] then table.insert(tagList, "Physical") end
                                                if st[SkillType.Fire] then table.insert(tagList, "Fire") end
                                                if st[SkillType.Cold] then table.insert(tagList, "Cold") end
                                                if st[SkillType.Lightning] then table.insert(tagList, "Lightning") end
                                                if st[SkillType.Chaos] then table.insert(tagList, "Chaos") end
                                                if st[SkillType.Channel] then table.insert(tagList, "Channel") end
                                                if st[SkillType.Brand] then table.insert(tagList, "Brand") end
                                                if st[SkillType.Slam] then table.insert(tagList, "Slam") end
                                                if st[SkillType.DestroysCorpse] then table.insert(tagList, "DestroysCorpse") end
                                                if st[SkillType.Triggerable] then table.insert(tagList, "Triggerable") end
                                                if st[SkillType.Totemable] then table.insert(tagList, "Totemable") end
                                                if st[SkillType.HasReservation] then table.insert(tagList, "HasReservation") end
                                                if st[SkillType.InbuiltTrigger] then table.insert(tagList, "InbuiltTrigger") end
                                                if st[SkillType.Triggered] then table.insert(tagList, "Triggered") end
                                                if st[SkillType.DisallowTriggerSupports] or st[SkillType.InbuiltTrigger] then table.insert(tagList, "NoTrigger") end

                                                table.insert(activeSkills, {
                                                    GemId = "ItemSkill:" .. sid,
                                                    Name = dispName,
                                                    GrantedEffectId = sid,
                                                    Color = ge.color or 3,
                                                    IsAttack = isAtk,
                                                    IsSpell = isSp,
                                                    IsMelee = st[SkillType.Melee] == true,
                                                    IsProjectile = st[SkillType.Projectile] == true,
                                                    IsArea = st[SkillType.Area] == true,
                                                    IsMinion = false,
                                                    IsDoT = st[SkillType.DamageOverTime] == true,
                                                    IsRetaliation = false,
                                                    GrantedByUniqueName = item.title,
                                                    GrantedBySlot = slotName,
                                                    GrantedSkillId = sid,
                                                    GrantedSkillLevel = tonumber(gs.level) or 20,
                                                    AllowedWeaponTypes = weapons,
                                                    Tags = tagList
                                                })
                                            end
                                        end
                                    end
                                end
                            end
                        end
                    end
                end
            end
        end
    end

    local verStr = (latestTreeVersion and latestTreeVersion:gsub("_", ".")) or launch.versionNumber or "PoB Community"
    return {
        PoBVersion = verStr,
        ActiveSkills = activeSkills,
        SupportGems = supportGems,
        AllGemNames = allGemNames,
        Uniques = uniques
    }
end

local lastBaselineKey = nil
local lastTreeKey = nil
local IMPORTED_MODE = false
local IMPORTED_SLOT_ITEM_IDS = {}
local IMPORTED_BASE_ITEM_MAX_ID = 0
local IMPORTED_UTILITY_GROUPS = {}
local IMPORTED_CUSTOM_MODS = ""
local IMPORTED_GRANTED_SKILL_ID = ""
local IMPORTED_GRANTED_SKILL_LEVEL = 0
local IMPORTED_GRANTED_UNIQUE_NAME = ""

local GEAR_SLOT_LIST = {
    "Weapon 1", "Weapon 2", "Helmet", "Body Armour",
    "Gloves", "Boots", "Belt", "Amulet", "Ring 1", "Ring 2"
}

local function applyPoBConfigInputs(cfg, pc)
    if not cfg or not cfg.input then return end
    local inp = cfg.input
    if not pc then return end

    local bossVal = pc.EnemyIsBoss
    if bossVal == "None" or bossVal == "Boss" or bossVal == "Pinnacle" or bossVal == "Uber" then
        inp.enemyIsBoss = bossVal
    end

    local boolMap = {
        UsePowerCharges = "usePowerCharges",
        UseFrenzyCharges = "useFrenzyCharges",
        UseEnduranceCharges = "useEnduranceCharges",
        BuffOnslaught = "buffOnslaught",
        BuffUnholyMight = "buffUnholyMight",
        BuffTailwind = "buffTailwind",
        ConditionFullLife = "conditionFullLife",
        ConditionLowLife = "conditionLowLife",
        ConditionLeeching = "conditionLeeching",
        ConditionOnConsecratedGround = "conditionOnConsecratedGround",
        ConditionEnemyChilled = "conditionEnemyChilled",
        ConditionEnemyFrozen = "conditionEnemyFrozen",
        ConditionEnemyShocked = "conditionEnemyShocked",
        ConditionEnemyIgnited = "conditionEnemyIgnited",
        ConditionEnemyBleeding = "conditionEnemyBleeding",
        ConditionEnemyPoisoned = "conditionEnemyPoisoned",
        ConditionEnemyIntimidated = "conditionEnemyIntimidated",
        ConditionEnemyUnnerved = "conditionEnemyUnnerved",
        ConditionEnemyCoveredInAsh = "conditionEnemyCoveredInAsh",
        ConditionEnemyMaimed = "conditionEnemyMaimed",
    }
    for csKey, pobKey in pairs(boolMap) do
        local v = pc[csKey]
        if v ~= nil then
            inp[pobKey] = v == true
        end
    end

    if pc.ConditionEnemyShocked and tonumber(pc.ShockEffectPct) and tonumber(pc.ShockEffectPct) > 0 then
        inp.conditionShockEffect = math.floor(tonumber(pc.ShockEffectPct))
    else
        inp.conditionShockEffect = nil
    end

    local wither = tonumber(pc.WitheredStacks) or 0
    if wither > 0 then
        inp.multiplierWitheredStackCount = math.min(15, math.floor(wither))
    else
        inp.multiplierWitheredStackCount = nil
    end
end

local IMPORTED_CLASS_ID = 0
local IMPORTED_ASC_ID = 0
local IMPORTED_NODE_IDS = {}
local IMPORTED_MASTERY_SELECTIONS = {}
local IMPORTED_AMULET_RAW = ""
local IMPORTED_TREE_DIRTY = false

local function handleSetImportedBuild(req)
    local xml = req and req.Xml
    if type(xml) ~= "string" or #xml < 20 then
        return { Success = false, Error = "Invalid or empty PoB XML payload" }
    end

    loadBuildFromXML(xml, req.Name or "Imported Character")
    build = __mainObject__.main.modes["BUILD"]
    IMPORTED_MODE = true
    IMPORTED_TREE_DIRTY = false
    lastBaselineKey = nil
    lastTreeKey = nil

    -- Snapshot original gear slot item IDs and highest item ID so flasks/jewels/items stay intact!
    IMPORTED_SLOT_ITEM_IDS = {}
    IMPORTED_BASE_ITEM_MAX_ID = 0
    IMPORTED_AMULET_RAW = ""
    local anointNotable = ""
    local itemsTab = build.itemsTab
    if itemsTab and itemsTab.items then
        for id, _ in pairs(itemsTab.items) do
            if type(id) == "number" and id > IMPORTED_BASE_ITEM_MAX_ID then
                IMPORTED_BASE_ITEM_MAX_ID = id
            end
        end
    end

    local equippedItems = {}
    local wepCat = "None"
    local isTwoHand = false
    if itemsTab and itemsTab.slots then
        for _, slotName in ipairs(GEAR_SLOT_LIST) do
            local sl = itemsTab.slots[slotName]
            local setSlot = itemsTab.activeItemSet and itemsTab.activeItemSet[slotName]
            local selId = (sl and sl.selItemId and sl.selItemId > 0 and sl.selItemId)
                or (setSlot and setSlot.selItemId and setSlot.selItemId > 0 and setSlot.selItemId)
                or 0
            IMPORTED_SLOT_ITEM_IDS[slotName] = selId
            local item = selId > 0 and itemsTab.items[selId] or nil
            if item then
                table.insert(equippedItems, {
                    Slot = slotName,
                    Name = item.title or item.name or item.baseName or "",
                    BaseType = item.baseName or "",
                    Rarity = item.rarity or ""
                })
                if slotName == "Weapon 1" and item.base then
                    wepCat = item.base.type or "None"
                    if item.base.tags and (item.base.tags.two_hand_weapon or item.base.tags.twohand) then
                        isTwoHand = true
                    end
                elseif slotName == "Amulet" and type(item.raw) == "string" then
                    IMPORTED_AMULET_RAW = item.raw
                    local foundAnoint = item.raw:match("Allocates ([^\r\n]+)")
                    if foundAnoint then
                        anointNotable = foundAnoint:gsub("%s+$", "")
                    end
                end
            end
        end
    end

    -- Snapshot all non-main enabled socket groups (auras, heralds, curses, marks, buffs) so they stay ACTIVE!
    IMPORTED_UTILITY_GROUPS = {}
    local activeAuras = {}
    local mainSkillName = ""
    local mainSkillSlot = "Body Armour"
    local mainSupportNames = {}
    local mainSkillCount = 1
    local mainSkillStageCount = 0
    local mainActiveSkillIndex = 1
    local skillsTab = build.skillsTab
    if skillsTab and skillsTab.socketGroupList then
        local mainIdx = build.mainSocketGroup or 1
        local triggerDeliveryNames = {
            ["arcanist brand"] = true,
            ["brand recall"] = true,
            ["spellslinger"] = true,
            ["cyclone"] = true,
        }
        for idx, grp in ipairs(skillsTab.socketGroupList) do
            if idx == mainIdx then
                if grp.slot and grp.slot ~= "" then mainSkillSlot = grp.slot end
                mainActiveSkillIndex = math.max(1, math.floor(tonumber(grp.mainActiveSkill) or 1))
                local activeGems = {}
                local supportGems = {}
                if grp.gemList then
                    for _, g in ipairs(grp.gemList) do
                        local gName = g.nameSpec or (g.gemData and g.gemData.name) or ""
                        local ge = g.gemData and g.gemData.grantedEffect
                        if g.enabled ~= false and gName ~= "" then
                            if ge and ge.support then
                                table.insert(supportGems, gName)
                            else
                                table.insert(activeGems, { name = gName, gem = g })
                            end
                        end
                    end
                end

                local chosen = nil
                if #activeGems == 1 then
                    chosen = activeGems[1]
                elseif #activeGems > 1 then
                    -- First try PoB's own selected displaySkillList[mainActiveSkill]
                    local disp = grp.displaySkillList and grp.displaySkillList[mainActiveSkillIndex]
                    local srcInst = disp and disp.activeEffect and disp.activeEffect.srcInstance
                    if srcInst then
                        for _, ag in ipairs(activeGems) do
                            if ag.gem == srcInst then
                                chosen = ag
                                break
                            end
                        end
                    end
                    -- If chosen is a pure trigger delivery gem (e.g., Arcanist Brand), prefer the actual damage skill
                    if chosen and triggerDeliveryNames[chosen.name:lower()] then
                        for _, ag in ipairs(activeGems) do
                            if not triggerDeliveryNames[ag.name:lower()] then
                                chosen = ag
                                break
                            end
                        end
                    end
                    if not chosen then
                        for _, ag in ipairs(activeGems) do
                            if not triggerDeliveryNames[ag.name:lower()] then
                                chosen = ag
                                break
                            end
                        end
                    end
                    if not chosen then chosen = activeGems[1] end
                end

                if chosen then
                    mainSkillName = chosen.name
                    mainSkillCount = math.max(1, math.floor(tonumber(chosen.gem.count) or 1))
                    mainSkillStageCount = math.max(0, math.floor(tonumber(chosen.gem.skillStageCount) or 0))
                    -- Preserve any co-socketed trigger/secondary active gems (e.g., Arcanist Brand, Cyclone) in the link
                    for _, ag in ipairs(activeGems) do
                        if ag ~= chosen then
                            table.insert(mainSupportNames, ag.name)
                        end
                    end
                end
                for _, sName in ipairs(supportGems) do
                    table.insert(mainSupportNames, sName)
                end
            elseif grp and grp.enabled ~= false and grp.gemList and #grp.gemList > 0 then
                grp._preserveFullDPS = (grp.includeInFullDPS == true)
                table.insert(IMPORTED_UTILITY_GROUPS, grp)
                for _, g in ipairs(grp.gemList) do
                    local ge = g.gemData and g.gemData.grantedEffect
                    if g.enabled ~= false and ge and not ge.support and g.nameSpec and g.nameSpec ~= "" then
                        table.insert(activeAuras, g.nameSpec)
                    end
                end
            end
        end

        -- Item-granted main skill detection & co-socketed support merging (e.g. Death's Oath -> Death Aura,
        -- The Whispering Ice -> Icestorm, Balefire -> Scorching Ray):
        -- In PoB, an item-granted skill lives in a sourceItem group while its support gems live in a companion
        -- socketGroup in the SAME slot; merge those supports into mainSupportNames so View B can optimize them!
        IMPORTED_GRANTED_SKILL_ID = ""
        IMPORTED_GRANTED_SKILL_LEVEL = 0
        IMPORTED_GRANTED_UNIQUE_NAME = ""
        local mainGrpRef = skillsTab.socketGroupList[mainIdx]
        if mainGrpRef and mainGrpRef.sourceItem and mainGrpRef.gemList and mainGrpRef.gemList[1] and mainGrpRef.gemList[1].skillId then
            local g1 = mainGrpRef.gemList[1]
            IMPORTED_GRANTED_SKILL_ID = g1.skillId
            IMPORTED_GRANTED_SKILL_LEVEL = tonumber(g1.level) or 20
            IMPORTED_GRANTED_UNIQUE_NAME = mainGrpRef.sourceItem.title or mainGrpRef.sourceItem.name or ""
            if mainSkillName == "" then
                local ge = data.skills and data.skills[g1.skillId]
                mainSkillName = (ge and ge.name) or g1.nameSpec or ""
            end
        elseif mainSkillName == "" then
            for _, grp in ipairs(skillsTab.socketGroupList) do
                if grp and grp.enabled ~= false and grp.sourceItem and grp.gemList and grp.gemList[1] then
                    local g1 = grp.gemList[1]
                    local sid = g1.skillId
                    local ge = sid and data.skills and data.skills[sid]
                    if ge and ge.name and not ge.support then
                        local st = ge.skillTypes or {}
                        local isDmg = st[SkillType.Damage] == true or st[SkillType.Attack] == true or st[SkillType.DamageOverTime] == true or st[SkillType.CausesBurning] == true
                        if isDmg then
                            mainSkillName = ge.name
                            if grp.slot and grp.slot ~= "" then mainSkillSlot = grp.slot end
                            IMPORTED_GRANTED_SKILL_ID = sid
                            IMPORTED_GRANTED_SKILL_LEVEL = tonumber(g1.level) or 20
                            IMPORTED_GRANTED_UNIQUE_NAME = grp.sourceItem.title or grp.sourceItem.name or ""
                            for ui = #IMPORTED_UTILITY_GROUPS, 1, -1 do
                                if IMPORTED_UTILITY_GROUPS[ui] == grp then
                                    table.remove(IMPORTED_UTILITY_GROUPS, ui)
                                    break
                                end
                            end
                            break
                        end
                    end
                end
            end
        end
        if IMPORTED_GRANTED_SKILL_ID ~= "" and #mainSupportNames == 0 and mainSkillSlot ~= "" then
            for ui = #IMPORTED_UTILITY_GROUPS, 1, -1 do
                local ugrp = IMPORTED_UTILITY_GROUPS[ui]
                if ugrp and not ugrp.sourceItem and ugrp.slot == mainSkillSlot and ugrp.gemList then
                    local onlySups = true
                    local foundSups = {}
                    for _, g in ipairs(ugrp.gemList) do
                        local ge = g.gemData and g.gemData.grantedEffect
                        if g.enabled ~= false then
                            if ge and ge.support and (g.nameSpec or g.gemData.name) then
                                table.insert(foundSups, g.nameSpec or g.gemData.name)
                            else
                                onlySups = false
                            end
                        end
                    end
                    if #foundSups > 0 then
                        for _, sn in ipairs(foundSups) do table.insert(mainSupportNames, sn) end
                        if onlySups then table.remove(IMPORTED_UTILITY_GROUPS, ui) end
                    end
                end
            end
        end
    end

    -- Extract character passive tree, masteries, keystones & PoB config metadata
    local spec = build.spec
    local classId = (spec and tonumber(spec.curClassId)) or 0
    local ascId = (spec and tonumber(spec.curAscendClassId)) or 0
    local className = (spec and spec.curClassName) or "Scion"
    local ascName = (spec and spec.curAscendClassName) or "None"
    IMPORTED_CLASS_ID = classId
    IMPORTED_ASC_ID = ascId
    IMPORTED_NODE_IDS = {}
    IMPORTED_MASTERY_SELECTIONS = {}
    local allocCount = 0
    local allocatedKeystones = {}
    if spec and spec.allocNodes then
        for nid, nd in pairs(spec.allocNodes) do
            local idNum = tonumber(nid)
            if idNum then
                allocCount = allocCount + 1
                table.insert(IMPORTED_NODE_IDS, idNum)
                if nd and nd.type == "Keystone" and nd.dn and nd.dn ~= "" then
                    table.insert(allocatedKeystones, nd.dn)
                end
            end
        end
    end
    local masteryOut = {}
    if spec and spec.masterySelections then
        for mid, eid in pairs(spec.masterySelections) do
            local mNum, eNum = tonumber(mid), tonumber(eid)
            if mNum and eNum then
                IMPORTED_MASTERY_SELECTIONS[mNum] = eNum
                masteryOut[tostring(mNum)] = eNum
            end
        end
    end

    local inp = (build.configTab and build.configTab.input) or {}
    IMPORTED_CUSTOM_MODS = tostring(inp.customMods or "")
    local cfgOut = {
        EnemyIsBoss = tostring(inp.enemyIsBoss or "Pinnacle"),
        UsePowerCharges = inp.usePowerCharges == true,
        UseFrenzyCharges = inp.useFrenzyCharges == true,
        UseEnduranceCharges = inp.useEnduranceCharges == true,
        BuffOnslaught = inp.buffOnslaught == true,
        BuffUnholyMight = inp.buffUnholyMight == true,
        BuffTailwind = inp.buffTailwind == true,
        ConditionFullLife = inp.conditionFullLife == true,
        ConditionLowLife = inp.conditionLowLife == true,
        ConditionLeeching = inp.conditionLeeching == true,
        ConditionOnConsecratedGround = inp.conditionOnConsecratedGround == true,
        ConditionEnemyChilled = inp.conditionEnemyChilled == true,
        ConditionEnemyFrozen = inp.conditionEnemyFrozen == true,
        ConditionEnemyShocked = inp.conditionEnemyShocked == true,
        ShockEffectPct = tonumber(inp.conditionShockEffect) or 15,
        ConditionEnemyIgnited = inp.conditionEnemyIgnited == true,
        ConditionEnemyBleeding = inp.conditionEnemyBleeding == true,
        ConditionEnemyPoisoned = inp.conditionEnemyPoisoned == true,
        ConditionEnemyIntimidated = inp.conditionEnemyIntimidated == true,
        ConditionEnemyUnnerved = inp.conditionEnemyUnnerved == true,
        ConditionEnemyCoveredInAsh = inp.conditionEnemyCoveredInAsh == true,
        ConditionEnemyMaimed = inp.conditionEnemyMaimed == true,
        WitheredStacks = tonumber(inp.multiplierWitheredStackCount) or 0,
        CustomMods = IMPORTED_CUSTOM_MODS
    }

    return {
        Success = true,
        ClassId = classId,
        AscendClassId = ascId,
        ClassName = className,
        AscendancyName = ascName,
        Level = tonumber(build.characterLevel) or 90,
        AllocatedNodes = allocCount,
        AllocatedNodeIds = IMPORTED_NODE_IDS,
        MasterySelections = masteryOut,
        AllocatedKeystones = allocatedKeystones,
        AnointNotable = anointNotable,
        MainSkillName = mainSkillName,
        MainSkillSlot = mainSkillSlot,
        MainSupportNames = mainSupportNames,
        MainSkillCount = mainSkillCount,
        MainSkillStageCount = mainSkillStageCount,
        MainActiveSkillIndex = mainActiveSkillIndex,
        WeaponBaseCategory = wepCat,
        UseTwoHandBaseline = isTwoHand,
        EquippedItems = equippedItems,
        ActiveAuras = activeAuras,
        Config = cfgOut
    }
end

local LEGION_KEYSTONE_BY_ID = nil
local TIMELESS_KS_BACKUP = nil

local function ensureLegionKeystoneIndex(spec)
    if LEGION_KEYSTONE_BY_ID then return LEGION_KEYSTONE_BY_ID end
    LEGION_KEYSTONE_BY_ID = {}
    if spec and spec.tree and spec.tree.legion and spec.tree.legion.nodes then
        for _, ln in ipairs(spec.tree.legion.nodes) do
            if ln.id and ln.id:find("_keystone_", 1, true) then
                LEGION_KEYSTONE_BY_ID[ln.id] = ln
            end
        end
    end
    return LEGION_KEYSTONE_BY_ID
end

local function restoreTimelessKeystone()
    local b = TIMELESS_KS_BACKUP
    if not b then return end
    local node = b.node
    node.dn = b.dn
    node.sd = b.sd
    node.name = b.name
    node.mods = b.mods
    node.modKey = b.modKey
    node.modList = b.modList
    node.keystoneMod = b.keystoneMod
    TIMELESS_KS_BACKUP = nil
end

local function applyTimelessKeystoneFast(spec, ksNodeId, matchStr)
    if not spec or not ksNodeId or ksNodeId <= 0 or not matchStr then
        restoreTimelessKeystone()
        return
    end
    if TIMELESS_KS_BACKUP and TIMELESS_KS_BACKUP.nodeId == ksNodeId and TIMELESS_KS_BACKUP.matchStr == matchStr then
        return
    end
    restoreTimelessKeystone()
    local ksNode = spec.nodes and spec.nodes[ksNodeId]
    local idx = ensureLegionKeystoneIndex(spec)
    local ln = idx[matchStr]
    if not ksNode or not ln then return end
    TIMELESS_KS_BACKUP = {
        nodeId = ksNodeId,
        matchStr = matchStr,
        node = ksNode,
        dn = ksNode.dn,
        sd = ksNode.sd,
        name = ksNode.name,
        mods = ksNode.mods,
        modKey = ksNode.modKey,
        modList = ksNode.modList,
        keystoneMod = ksNode.keystoneMod,
    }
    ksNode.dn = ln.dn
    ksNode.sd = ln.sd
    ksNode.name = ln.name
    ksNode.mods = ln.mods
    ksNode.modKey = ln.modKey
    ksNode.modList = ln.modList
    ksNode.keystoneMod = ln.keystoneMod
end

local function handleClearImportedBuild()
    restoreTimelessKeystone()
    IMPORTED_MODE = false
    IMPORTED_TREE_DIRTY = false
    IMPORTED_SLOT_ITEM_IDS = {}
    IMPORTED_BASE_ITEM_MAX_ID = 0
    IMPORTED_UTILITY_GROUPS = {}
    IMPORTED_CUSTOM_MODS = ""
    IMPORTED_NODE_IDS = {}
    IMPORTED_MASTERY_SELECTIONS = {}
    IMPORTED_AMULET_RAW = ""
    lastBaselineKey = nil
    lastTreeKey = nil
    newBuild()
    build = __mainObject__.main.modes["BUILD"]
    return { Success = true }
end

local function applySolvedTree(treeSpec, fullRebuild)
    local spec = build and build.spec
    if not spec then return false end

    if IMPORTED_MODE then
        -- Allow explicit Build Optimizer tree perturbations in IMPORTED_MODE; restore original tree when omitted!
        if not treeSpec or not treeSpec.NodeIds or #treeSpec.NodeIds == 0 then
            if IMPORTED_TREE_DIRTY then
                restoreTimelessKeystone()
                spec:ImportFromNodeList(nil, IMPORTED_CLASS_ID, IMPORTED_ASC_ID, 0, IMPORTED_NODE_IDS, {}, IMPORTED_MASTERY_SELECTIONS)
                IMPORTED_TREE_DIRTY = false
                lastTreeKey = nil
            end
            return false
        end
        IMPORTED_TREE_DIRTY = true
    end

    if not treeSpec or not treeSpec.NodeIds or #treeSpec.NodeIds == 0 then
        restoreTimelessKeystone()
        if lastTreeKey ~= nil then
            lastTreeKey = nil
            spec:ResetNodes()
        end
        return false
    end

    local classId = tonumber(treeSpec.ClassId) or 0
    local ascId = tonumber(treeSpec.AscendClassId) or 0
    local firstId = treeSpec.NodeIds[1] or 0
    local midId = treeSpec.NodeIds[math.floor(#treeSpec.NodeIds / 2) + 1] or 0
    local lastId = treeSpec.NodeIds[#treeSpec.NodeIds] or 0
    local treeHash = tostring(treeSpec.TreeHash or "")
    local fullKey = string.format("%s|%d|%d|%d|%s|%d|%d|%d", treeHash, classId, ascId, #treeSpec.NodeIds, fullRebuild and "F" or "Q", firstId, midId, lastId)
    if not fullRebuild and lastTreeKey == fullKey then return true end
    lastTreeKey = fullKey

    if fullRebuild then
        restoreTimelessKeystone()
        -- Full PoB ImportFromNodeList builds visual paths, Masteries & valid export tree URLs for Copy PoB Code!
        local masteryTbl = {}
        if treeSpec.MasterySelections then
            for k, v in pairs(treeSpec.MasterySelections) do
                local mid, eid = tonumber(k), tonumber(v)
                if mid and eid then masteryTbl[mid] = eid end
            end
        end
        spec:ImportFromNodeList(nil, classId, ascId, 0, treeSpec.NodeIds, {}, masteryTbl)
        return true
    end

    -- Fast hot-path tree application (< 0.05 ms, skips GUI BuildAllDependsAndPaths)
    local cls = spec.tree.classes[classId] or spec.tree.classes[0]
    local asc = (cls.classes and cls.classes[ascId]) or (cls.classes and cls.classes[0]) or { name = "None", id = "None" }
    for _, node in pairs(spec.allocNodes) do
        node.alloc = false
    end
    wipeTable(spec.allocNodes)
    wipeTable(spec.masterySelections)

    spec.curClassId = classId
    spec.curClass = cls
    spec.curClassName = cls.name
    spec.curAscendClassId = ascId
    spec.curAscendClass = asc
    spec.curAscendClassName = asc.name or "None"
    spec.curAscendClassBaseName = asc.id or asc.name or "None"

    if cls.startNodeId and spec.nodes[cls.startNodeId] then
        local sn = spec.nodes[cls.startNodeId]
        sn.alloc = true
        spec.allocNodes[sn.id] = sn
    end
    if asc.startNodeId and spec.nodes[asc.startNodeId] then
        local an = spec.nodes[asc.startNodeId]
        an.alloc = true
        spec.allocNodes[an.id] = an
    end

    for _, rawId in ipairs(treeSpec.NodeIds) do
        local nid = tonumber(rawId)
        local node = nid and spec.nodes[nid]
        if node and node.type ~= "Mastery" then
            node.alloc = true
            spec.allocNodes[nid] = node
        end
    end

    -- Apply selected Passive Tree Masteries natively via pre-processed spec.tree.masteryEffects!
    if treeSpec.MasterySelections and spec.tree and spec.tree.masteryEffects then
        for k, v in pairs(treeSpec.MasterySelections) do
            local nid, eid = tonumber(k), tonumber(v)
            local node = nid and spec.nodes[nid]
            local fx = eid and spec.tree.masteryEffects[eid]
            if node and node.type == "Mastery" and fx then
                spec.masterySelections[nid] = eid
                node.sd = fx.sd
                node.modList = fx.modList
                node.alloc = true
                spec.allocNodes[nid] = node
            end
        end
    end
    return true
end

local function resetProducerBuffInputs(inp)
    inp.usePowerCharges = false
    inp.useFrenzyCharges = false
    inp.useEnduranceCharges = false
    inp.buffOnslaught = false
    inp.buffTailwind = false
    inp.conditionEnemyIntimidated = false
    inp.conditionEnemyUnnerved = false
    inp.conditionLeeching = false
    inp.conditionOnConsecratedGround = false
    inp.conditionEnemyShocked = false
    inp.conditionShockEffect = nil
    inp.multiplierWitheredStackCount = nil
    inp.conditionEnemyChilled = false
    inp.conditionEnemyIgnited = false
    inp.configResonanceCount = nil
end

local function applyBaselineConfig(b, hasSolvedTree, solvedTree, equippedBySlot)
    b = b or {}
    local pc = b.PoBConfig
    local pcJson = pc and dkjson.encode(pc) or ""
    local genBuffs = (solvedTree and solvedTree.GeneratedBuffFlags) or nil
    -- Filter slot-gated Eldritch buffs (e.g. "Intimidated:Gloves") so they ONLY activate when that rare slot is NOT replaced by a Unique!
    local resolvedBuffs = {}
    if genBuffs and #genBuffs > 0 then
        for _, rawBf in ipairs(genBuffs) do
            local colonPos = rawBf:find(":", 1, true)
            if colonPos then
                local bName = rawBf:sub(1, colonPos - 1)
                local reqSlot = rawBf:sub(colonPos + 1)
                local hasUniInSlot = equippedBySlot and equippedBySlot[reqSlot] and equippedBySlot[reqSlot] ~= ""
                if not hasUniInSlot then
                    table.insert(resolvedBuffs, bName)
                end
            else
                table.insert(resolvedBuffs, rawBf)
            end
        end
    end
    local genKey = (#resolvedBuffs > 0) and table.concat(resolvedBuffs, ",") or ""

    if IMPORTED_MODE then
        local key = "IMP|" .. pcJson
        if lastBaselineKey == key then return end
        lastBaselineKey = key

        local cfg = build.configTab
        if cfg and cfg.input then
            applyPoBConfigInputs(cfg, pc)
            if pc and pc.CustomMods ~= nil then
                cfg.input.customMods = tostring(pc.CustomMods)
            else
                cfg.input.customMods = IMPORTED_CUSTOM_MODS
            end
            cfg:BuildModList()
        end
        return
    end

    local lvl = b.CharacterLevel or 90
    local isBoss = b.IsBossConfig ~= false

    if hasSolvedTree then
        local key = string.format("TREE|%d|%s|%s|%s", lvl, tostring(isBoss), pcJson, genKey)
        if lastBaselineKey == key then return end
        lastBaselineKey = key

        build.characterLevel = lvl
        build.characterLevelAutoMode = false

        -- Real 110-point passive tree + Ascendancy + Masteries + Jewels + Auras provide ALL core stats!
        local customLines = {
            "+20% to all Elemental Resistances"
        }
        if pc and type(pc.CustomMods) == "string" and pc.CustomMods ~= "" then
            table.insert(customLines, pc.CustomMods)
        end

        local cfg = build.configTab
        cfg.input.customMods = table.concat(customLines, "\n")
        cfg.input.enemyIsBoss = isBoss and "Pinnacle" or "None"
        -- Always reset producer-gated buff fields before applying pc + genBuffs so stale state NEVER leaks across evals!
        local inp = cfg.input
        resetProducerBuffInputs(inp)
        applyPoBConfigInputs(cfg, pc)
        -- Producer-Gated Honest Combat Buffs: ONLY enable flags backed by an actual equipped producer!
        if #resolvedBuffs > 0 then
            for _, bf in ipairs(resolvedBuffs) do
                if bf == "PowerCharges" then inp.usePowerCharges = true
                elseif bf == "FrenzyCharges" then inp.useFrenzyCharges = true
                elseif bf == "EnduranceCharges" then inp.useEnduranceCharges = true
                elseif bf == "Onslaught" then inp.buffOnslaught = true
                elseif bf == "Tailwind" then inp.buffTailwind = true
                elseif bf == "Intimidated" then inp.conditionEnemyIntimidated = true
                elseif bf == "Unnerved" then inp.conditionEnemyUnnerved = true
                elseif bf == "Leeching" then inp.conditionLeeching = true
                elseif bf == "ConsecratedGround" then inp.conditionOnConsecratedGround = true
                elseif bf == "Shocked" then inp.conditionEnemyShocked = true; inp.conditionShockEffect = math.max(tonumber(inp.conditionShockEffect) or 0, 15)
                elseif bf == "Withered" then inp.multiplierWitheredStackCount = math.max(tonumber(inp.multiplierWitheredStackCount) or 0, 10)
                elseif bf == "Chilled" then inp.conditionEnemyChilled = true
                elseif bf == "Ignited" then inp.conditionEnemyIgnited = true
                elseif bf == "Trinity" then inp.configResonanceCount = 50
                end
            end
        end
        cfg:BuildModList()
        return
    end

    local incDmg = b.BaselineIncDamagePct or 250
    local incSpd = b.BaselineIncSpeedPct or 40
    local incCrit = b.BaselineIncCritPct or 200
    local critMulti = b.BaselineCritMultiPct or 100
    local flatLife = b.BaselineFlatLife or 250
    local incLife = b.BaselineIncLifePct or 130
    local allRes = b.BaselineAllResPct or 30

    local key = string.format("%d|%.1f|%.1f|%.1f|%.1f|%.1f|%.1f|%.1f|%s|%s",
        lvl, incDmg, incSpd, incCrit, critMulti, flatLife, incLife, allRes, tostring(isBoss), pcJson)
    if lastBaselineKey == key then
        return
    end
    lastBaselineKey = key

    build.characterLevel = lvl
    build.characterLevelAutoMode = false

    -- Standardised invariant passive-tree proxy in Custom Modifiers (used when AutoSolvePassiveTree is OFF)
    local customLines = {
        string.format("%.0f%% increased Damage", incDmg),
        string.format("%.0f%% increased Attack and Cast Speed", incSpd),
        string.format("%.0f%% increased Global Critical Strike Chance", incCrit),
        string.format("+%.0f%% to Global Critical Strike Multiplier", critMulti),
        string.format("+%.0f to maximum Life", flatLife),
        string.format("%.0f%% increased maximum Life", incLife),
        string.format("+%.0f%% to all Elemental Resistances", allRes),
        "+280 to all Attributes",
        "+2500 to Accuracy Rating",
        "100% increased Mana Regeneration Rate",
        "+300 to maximum Mana",
    }
    if pc and type(pc.CustomMods) == "string" and pc.CustomMods ~= "" then
        table.insert(customLines, pc.CustomMods)
    end

    local cfg = build.configTab
    cfg.input.customMods = table.concat(customLines, "\n")
    cfg.input.enemyIsBoss = isBoss and "Pinnacle" or "None"
    -- Reset producer-gated buff fields here too so solved-tree buffs NEVER leak into SkillBaseProfile!
    resetProducerBuffInputs(cfg.input)
    applyPoBConfigInputs(cfg, pc)
    cfg:BuildModList()
end

local function clearAndEquipItems(equippedBySlot, weaponCategory, useTwoHand, gearTier, solvedTree, fullRebuild, offhandMode)
    local itemsTab = build.itemsTab
    equippedBySlot = equippedBySlot or {}

    if IMPORTED_MODE then
        -- Preserve ALL imported items, flasks, and jewels (id <= IMPORTED_BASE_ITEM_MAX_ID)!
        for id, _ in pairs(itemsTab.items) do
            if type(id) == "number" and id > IMPORTED_BASE_ITEM_MAX_ID then
                itemsTab.items[id] = nil
            end
        end
        for i = #itemsTab.itemOrderList, 1, -1 do
            if (itemsTab.itemOrderList[i] or 0) > IMPORTED_BASE_ITEM_MAX_ID then
                table.remove(itemsTab.itemOrderList, i)
            end
        end
        for _, slotName in ipairs(GEAR_SLOT_LIST) do
            local origId = IMPORTED_SLOT_ITEM_IDS[slotName] or 0
            local sl = itemsTab.slots[slotName]
            if sl then sl.selItemId = origId end
            if itemsTab.activeItemSet and itemsTab.activeItemSet[slotName] then
                itemsTab.activeItemSet[slotName].selItemId = origId
            end
        end

        local nextId = IMPORTED_BASE_ITEM_MAX_ID + 1
        local function equipOverride(slotName, rawText)
            local slot = itemsTab.slots[slotName]
            if not slot then return nil end
            local prefix = (slotName == "Weapon 2" or slotName == "Ring 2") and "ALT" or nil
            local srcItem = getOrCreateItem(rawText, prefix)
            if not srcItem then return nil end
            local id = nextId
            nextId = nextId + 1
            srcItem.id = id
            itemsTab.items[id] = srcItem
            table.insert(itemsTab.itemOrderList, id)
            slot.selItemId = id
            if itemsTab.activeItemSet and itemsTab.activeItemSet[slotName] then
                itemsTab.activeItemSet[slotName].selItemId = id
            end
            return srcItem
        end

        local w1Raw = equippedBySlot["Weapon 1"]
        if w1Raw and w1Raw ~= "" then
            local w1Item = equipOverride("Weapon 1", w1Raw)
            if w1Item and w1Item.base and w1Item.base.tags and (w1Item.base.tags.two_hand_weapon or w1Item.base.tags.twohand) then
                if w1Item.base.type ~= "Bow" and itemsTab.slots["Weapon 2"] then
                    itemsTab.slots["Weapon 2"].selItemId = 0
                    if itemsTab.activeItemSet and itemsTab.activeItemSet["Weapon 2"] then
                        itemsTab.activeItemSet["Weapon 2"].selItemId = 0
                    end
                end
            end
        end

        local anointOv = (solvedTree and solvedTree.AnointNotable) or ""
        for slotName, uRaw in pairs(equippedBySlot) do
            if slotName ~= "Weapon 1" and uRaw and uRaw ~= "" then
                local rawUse = uRaw
                if slotName == "Amulet" and anointOv ~= "" and not rawUse:find("Allocates ", 1, true) then
                    rawUse = rawUse .. "\nAllocates " .. anointOv .. "\n"
                end
                equipOverride(slotName, rawUse)
            end
        end

        -- Support Amulet Anoint perturbations directly on the imported character's equipped Amulet!
        if anointOv ~= "" and (not equippedBySlot["Amulet"] or equippedBySlot["Amulet"] == "") and IMPORTED_AMULET_RAW ~= "" then
            local modAmulet = IMPORTED_AMULET_RAW
            if modAmulet:find("Allocates [^\r\n]+") then
                modAmulet = modAmulet:gsub("Allocates [^\r\n]+", "Allocates " .. anointOv, 1)
            else
                modAmulet = modAmulet .. "\nAllocates " .. anointOv .. "\n"
            end
            equipOverride("Amulet", modAmulet)
        end
        return
    end

    -- Generic Baseline Mode: clear item table, flasks, and socketed jewels, then equip adaptive rares + uniques + flasks + timeless jewel
    wipeTable(itemsTab.items)
    wipeTable(itemsTab.itemOrderList)
    if build.spec and build.spec.jewels then
        wipeTable(build.spec.jewels)
    end
    for slotName, slot in pairs(itemsTab.slots) do
        slot.selItemId = 0
        if slot.active ~= nil then slot.active = false end
        if itemsTab.activeItemSet and itemsTab.activeItemSet[slotName] then
            itemsTab.activeItemSet[slotName].selItemId = 0
            if itemsTab.activeItemSet[slotName].active ~= nil then
                itemsTab.activeItemSet[slotName].active = false
            end
        end
    end

    local nextId = 1
    local function equipRaw(slotName, rawText, isActive)
        local slot = itemsTab.slots[slotName]
        if not slot then return nil end
        local prefix = (slotName == "Weapon 2" or slotName == "Ring 2") and "ALT" or nil
        local srcItem = getOrCreateItem(rawText, prefix)
        if not srcItem then return nil end
        -- Assign item.id and sync activeItemSet so SaveDB/Copy PoB Code exports every equipped item!
        local id = nextId
        nextId = nextId + 1
        srcItem.id = id
        itemsTab.items[id] = srcItem
        table.insert(itemsTab.itemOrderList, id)
        slot.selItemId = id
        if isActive ~= nil then slot.active = isActive end
        if itemsTab.activeItemSet and itemsTab.activeItemSet[slotName] then
            itemsTab.activeItemSet[slotName].selItemId = id
            if isActive ~= nil then itemsTab.activeItemSet[slotName].active = isActive end
        end
        return srcItem
    end

    -- Check Weapon 1 first to see if it's two-handed or a Bow
    local w1Raw = equippedBySlot["Weapon 1"]
    local isTwoHandEquipped = false
    local isBowEquipped = false
    local w1Item = nil
    if w1Raw and w1Raw ~= "" then
        w1Item = equipRaw("Weapon 1", w1Raw)
        if w1Item and w1Item.base then
            if w1Item.base.type == "Bow" then isBowEquipped = true end
            if w1Item.base.tags and (w1Item.base.tags.two_hand_weapon or w1Item.base.tags.twohand) then
                isTwoHandEquipped = true
            end
        end
    else
        local baseWep = getTierBaselineWeapon(weaponCategory, gearTier)
        w1Item = equipRaw("Weapon 1", baseWep)
        if w1Item and w1Item.base then
            if w1Item.base.type == "Bow" then isBowEquipped = true end
            if w1Item.base.tags and (w1Item.base.tags.two_hand_weapon or w1Item.base.tags.twohand) then
                isTwoHandEquipped = true
            end
        end
    end

    -- Offhand (Weapon 2): supports Quiver (Bow), Dual Wield (matching 1H weapon), or Shield!
    local w2Raw = equippedBySlot["Weapon 2"]
    if not isTwoHandEquipped then
        if w2Raw and w2Raw ~= "" then
            equipRaw("Weapon 2", w2Raw)
        elseif offhandMode == "DualWield" then
            -- Equip a matching rare 1H weapon in Weapon 2 for genuine Dual Wield evaluation!
            local ohCat = weaponCategory
            if w1Item and w1Item.base and w1Item.base.type and BASELINE_WEAPONS[w1Item.base.type] then
                if weaponCategory == "Spell" then ohCat = "Spell"
                elseif not TIER_ELE_WEAPONS[weaponCategory] then ohCat = w1Item.base.type end
            end
            equipRaw("Weapon 2", getTierBaselineWeapon(ohCat, gearTier))
        else
            equipRaw("Weapon 2", getTierBaselineShield(weaponCategory, gearTier, solvedTree))
        end
    elseif isBowEquipped or weaponCategory == "Bow" or weaponCategory == "EleBow" then
        -- Bows can equip a Quiver in Weapon 2!
        if w2Raw and w2Raw ~= "" then
            equipRaw("Weapon 2", w2Raw)
        else
            equipRaw("Weapon 2", getTierBaselineQuiver(gearTier))
        end
    end

    -- Armour & Jewellery slots: equip specified unique (with Amulet Anoint if applicable) or adaptive rare
    local anoint = (solvedTree and solvedTree.AnointNotable) or ""
    for slotName, _ in pairs(BASELINE_RARES) do
        local uRaw = equippedBySlot[slotName]
        if uRaw and uRaw ~= "" then
            if slotName == "Amulet" and anoint ~= "" and not uRaw:find("Allocates ", 1, true) then
                uRaw = uRaw .. "\nAllocates " .. anoint .. "\n"
            end
            equipRaw(slotName, uRaw)
        else
            equipRaw(slotName, getAdaptiveBaselineRare(slotName, gearTier, solvedTree))
        end
    end

    -- Automated Utility Flasks & Tinctures (Slot 1 = Life Flask [inactive] or 5th utility for CI; Slots 2..5 = Active!)
    -- Anti-"PoB Warrior" guard (v0.30.0): 1-use unique burst flasks (BottledFaith, DyingSun) are ONLY
    -- ticked active on Pinnacle Bosses when backed by Pathfinder, The Traitor (Balbala), or Mageblood!
    if solvedTree and solvedTree.ActiveFlasks and #solvedTree.ActiveFlasks > 0 then
        local isCI = solvedTree.DefenseProfile == "CI_ES"
        local isBossNow = (build.configTab and build.configTab.input and build.configTab.input.enemyIsBoss ~= "None")
        local hasMageblood = equippedBySlot["Belt"] and equippedBySlot["Belt"]:find("Mageblood", 1, true) ~= nil
        local hasFlaskEngine = (solvedTree.AscendancyName == "Pathfinder")
            or (solvedTree.TimelessJewelName and solvedTree.TimelessJewelName:find("Balbala", 1, true) ~= nil)
            or hasMageblood
        if not isCI then
            equipRaw("Flask 1", AUTOMATED_FLASKS["Life"], false)
        end
        local startSlot = isCI and 1 or 2
        local maxSlots = isCI and 5 or 4
        for fi = 1, math.min(maxSlots, #solvedTree.ActiveFlasks) do
            local fkName = solvedTree.ActiveFlasks[fi]
            local fkRaw = AUTOMATED_FLASKS[fkName]
            if fkRaw then
                local isBurstUnique = (fkName == "BottledFaith" or fkName == "DyingSun")
                local isActive = (not isBurstUnique) or (not isBossNow) or hasFlaskEngine
                equipRaw("Flask " .. tostring(startSlot + fi - 1), fkRaw, isActive)
            end
        end
    end

    -- Socket allocated Rare / Unique Jewels into their allocated tree Jewel Sockets!
    local anySocketed = false
    if solvedTree and solvedTree.SocketedJewels then
        for k, rawJ in pairs(solvedTree.SocketedJewels) do
            local sockId = math.floor(tonumber(k) or 0)
            local sockSlot = "Jewel " .. tostring(sockId)
            if sockId > 0 and rawJ and rawJ ~= "" and itemsTab.slots[sockSlot] then
                local jItem = equipRaw(sockSlot, rawJ)
                if jItem and build.spec and build.spec.jewels then
                    build.spec.jewels[sockId] = jItem.id
                    anySocketed = true
                end
            end
        end
    end

    -- Timeless Jewel socketing into an allocated tree Jewel Socket (0.005 ms O(1) Keystone swap on hot path; full rebuild on export!)
    local hasTimelessNow = false
    local timelessItem = nil
    local timelessSockId = 0
    if solvedTree and solvedTree.TimelessSocketNodeId and solvedTree.TimelessSocketNodeId > 0
        and solvedTree.TimelessJewelRaw and solvedTree.TimelessJewelRaw ~= "" then
        local sockId = math.floor(tonumber(solvedTree.TimelessSocketNodeId) or 0)
        local sockSlot = "Jewel " .. tostring(sockId)
        if sockId > 0 and itemsTab.slots[sockSlot] then
            local jItem = equipRaw(sockSlot, solvedTree.TimelessJewelRaw)
            if jItem and build.spec and build.spec.jewels then
                build.spec.jewels[sockId] = jItem.id
                hasTimelessNow = true
                timelessItem = jItem
                timelessSockId = sockId
                anySocketed = true
            end
        end
    end

    if fullRebuild then
        restoreTimelessKeystone()
        if anySocketed and itemsTab.UpdateSockets then itemsTab:UpdateSockets() end
        if (hasTimelessNow or HAD_TIMELESS_JEWEL) and build.spec and build.spec.BuildAllDependsAndPaths then
            build.spec:BuildAllDependsAndPaths()
        end
    else
        -- Hot path: O(1) Conqueror Keystone swap without 250ms BuildAllDependsAndPaths!
        if hasTimelessNow and timelessItem and timelessItem.jewelData and timelessItem.jewelData.conqueredBy and build.spec then
            local cb = timelessItem.jewelData.conqueredBy
            local matchStr = cb.conqueror and (tostring(cb.conqueror.type) .. "_keystone_" .. tostring(cb.conqueror.id)) or nil
            local ksId = math.floor(tonumber(solvedTree.TimelessKeystoneNodeId) or 0)
            if ksId <= 0 and timelessSockId > 0 and build.spec.nodes and build.spec.allocNodes then
                local sn = build.spec.nodes[timelessSockId]
                if sn then
                    local bestDistSq = 1800 * 1800
                    for nid, nd in pairs(build.spec.allocNodes) do
                        if nd.type == "Keystone" and nd.x and sn.x then
                            local dx, dy = nd.x - sn.x, nd.y - sn.y
                            local d2 = dx * dx + dy * dy
                            if d2 <= bestDistSq then
                                bestDistSq = d2
                                ksId = nid
                            end
                        end
                    end
                end
            end
            applyTimelessKeystoneFast(build.spec, ksId, matchStr)
        else
            restoreTimelessKeystone()
        end
    end
    HAD_TIMELESS_JEWEL = hasTimelessNow
end

-- Pre-index gems by exact lowercase name for O(1) lookup (and fast support resolution)
local GEM_BY_NAME = {}
for gemId, gem in pairs(data.gems) do
    if gem and gem.name then
        local key = gem.name:lower()
        -- Prefer non-legacy gems when names collide
        if not GEM_BY_NAME[key] or (GEM_BY_NAME[key].data.grantedEffect and GEM_BY_NAME[key].data.grantedEffect.legacy) then
            GEM_BY_NAME[key] = { id = gemId, data = gem }
        end
    end
end

local function getEquippedSlotSocketCap(slotName)
    local itemsTab = build.itemsTab
    if not itemsTab or not itemsTab.slots then return 4 end
    -- The Bringer of Rain disables Body Armour sockets
    if slotName == "Body Armour" then
        local hsl = itemsTab.slots["Helmet"]
        local hit = hsl and itemsTab.items[hsl.selItemId]
        if hit and hit.title and hit.title:lower():find("bringer of rain", 1, true) then
            return 0
        end
    end
    local sl = itemsTab.slots[slotName]
    local it = sl and itemsTab.items[sl.selItemId]
    if it then
        if it.selectableSocketCount ~= nil then
            return math.max(0, tonumber(it.selectableSocketCount) or 0)
        end
        if it.base then
            if it.base.type == "Quiver" then return 0 end
            if it.base.socketLimit ~= nil then return math.max(0, tonumber(it.base.socketLimit) or 0) end
        end
    end
    if slotName == "Body Armour" then return 6 end
    if slotName == "Weapon 1" then return 3 end
    if slotName == "Weapon 2" then
        local w1sl = itemsTab.slots["Weapon 1"]
        local w1it = w1sl and itemsTab.items[w1sl.selItemId]
        if w1it and w1it.base and w1it.base.tags and (w1it.base.tags.two_hand_weapon or w1it.base.tags.twohand) then
            return 0
        end
        return 3
    end
    return 4
end

local function setupSkillGroups(skillGemName, supportGemNames, gemLevel, gemQuality, mainSlot, secondaryGroups, auraGemNames, mainStageCount, mainSkillCount, mainActiveIdx, auraEnlightenLvl, gearTier, grantedSkillId, grantedSkillLevel)
    local skillsTab = build.skillsTab
    wipeTable(skillsTab.socketGroupList)

    local function makeGemInstance(nameSpec, lvl, qual, allowCorruptPlusOne)
        if not nameSpec then return nil end
        local key = nameSpec:lower()
        local entry = GEM_BY_NAME[key]
        if not entry and key:sub(-8) == " support" then
            entry = GEM_BY_NAME[key:sub(1, -9)]
        end
        if not entry then return nil end
        local gemData = entry.data
        local maxLvl = (gemData.naturalMaxLevel or 20) + (allowCorruptPlusOne and 1 or 0)
        local useLvl = math.min(lvl or 20, maxLvl)
        return {
            gemId = entry.id,
            nameSpec = gemData.name,
            gemData = gemData,
            level = useLvl,
            quality = qual or 20,
            qualityId = "Default",
            enabled = true,
            enableGlobal1 = true,
            enableGlobal2 = true,
            count = 1,
        }
    end

    local slotSocketsUsed = {}
    local function markSlotUsed(slotName, count)
        if not slotName or slotName == "" then return end
        slotSocketsUsed[slotName] = (slotSocketsUsed[slotName] or 0) + (count or 0)
    end
    local function findFreeSlotForGems(needed, preferredSlots)
        for _, sl in ipairs(preferredSlots) do
            local cap = getEquippedSlotSocketCap(sl)
            local used = slotSocketsUsed[sl] or 0
            if (cap - used) >= needed then
                return sl, cap - used
            end
        end
        -- Fallback to slot with highest remaining capacity >= 1
        local bestSl, bestRem = nil, 0
        for _, sl in ipairs(preferredSlots) do
            local rem = getEquippedSlotSocketCap(sl) - (slotSocketsUsed[sl] or 0)
            if rem > bestRem then bestSl = sl; bestRem = rem end
        end
        return bestSl, bestRem
    end

    local function buildGroup(activeName, sups, slotName, includeFull, stageCount, skillCount, activeIdx, itemGrantedSid, itemGrantedLvl)
        local targetSlot = (slotName and slotName ~= "") and slotName or "Body Armour"
        local gemList = {}
        local isItemGranted = (itemGrantedSid ~= nil and itemGrantedSid ~= "")

        if isItemGranted then
            -- Native PoB item-granted skill (e.g. Death's Oath -> Death Aura, The Whispering Ice -> Icestorm):
            -- Socket ONLY support gems into the granting item's slot (up to selectableSocketCount),
            -- and create PoB's native sourceItem group for the granted active skill!
            local cap = math.max(1, getEquippedSlotSocketCap(targetSlot))
            if sups then
                for _, supName in ipairs(sups) do
                    if #gemList >= cap then break end
                    local sg = makeGemInstance(supName, gemLevel, gemQuality, false)
                    if sg then table.insert(gemList, sg) end
                end
            end
            if #gemList > 0 then
                local supGrp = {
                    enabled = true,
                    includeInFullDPS = false,
                    slot = targetSlot,
                    label = "Supports (" .. tostring(activeName) .. ")",
                    mainActiveSkill = 1,
                    mainActiveSkillCalcs = 1,
                    gemList = gemList,
                    displaySkillList = {},
                    displaySkillListCalcs = {},
                }
                table.insert(skillsTab.socketGroupList, supGrp)
                skillsTab:ProcessSocketGroup(supGrp)
                markSlotUsed(targetSlot, #gemList)
            end

            local ge = data.skills and data.skills[itemGrantedSid]
            local slObj = build.itemsTab and build.itemsTab.slots[targetSlot]
            local srcItem = slObj and build.itemsTab.items[slObj.selItemId]
            local gsMatch = nil
            if srcItem and srcItem.grantedSkills then
                for _, gs in ipairs(srcItem.grantedSkills) do
                    if gs.skillId == itemGrantedSid then gsMatch = gs; break end
                end
            end
            local effLvl = (itemGrantedLvl and itemGrantedLvl > 0) and itemGrantedLvl or (gsMatch and gsMatch.level) or 20
            local effCnt = (skillCount and skillCount > 1) and skillCount or 1
            -- Honest geometric Rain+Area multi-projectile overlap (e.g. Starfall 22 falling stars -> ~5 overlapping boss hits):
            -- Driven purely by PoB's SkillType.Rain + SkillType.Area + base_number_of_projectiles (ZERO hardcoding!).
            if effCnt == 1 and ge and ge.skillTypes and ge.skillTypes[SkillType.Rain] and ge.skillTypes[SkillType.Area] and ge.stats and ge.levels then
                local lvlTbl = ge.levels[effLvl] or ge.levels[20]
                if lvlTbl then
                    for si, sName in ipairs(ge.stats) do
                        if sName == "base_number_of_projectiles" then
                            local nProj = tonumber(lvlTbl[si]) or 0
                            if nProj >= 8 then
                                effCnt = math.max(1, math.min(8, math.floor(nProj * 0.22 + 0.5)))
                            end
                            break
                        end
                    end
                end
            end
            local grantedInst = {
                skillId = itemGrantedSid,
                nameSpec = (ge and ge.name) or activeName,
                level = effLvl,
                quality = 0,
                enabled = true,
                fromItem = true,
                triggered = gsMatch and gsMatch.triggered or nil,
                triggerChance = gsMatch and gsMatch.triggerChance or nil,
                noSupports = gsMatch and gsMatch.noSupports or nil,
                enableGlobal1 = true,
                enableGlobal2 = true,
                count = effCnt,
            }
            if stageCount and stageCount > 0 then
                grantedInst.skillStageCount = stageCount
            end
            local gGrp = {
                enabled = true,
                includeInFullDPS = (includeFull == true) or (effCnt > 1),
                groupCount = (effCnt > 1) and effCnt or nil,
                slot = targetSlot,
                source = (gsMatch and gsMatch.source) or (srcItem and srcItem.modSource) or ("Item:" .. targetSlot),
                sourceItem = srcItem,
                noSupports = gsMatch and gsMatch.noSupports or nil,
                mainActiveSkill = 1,
                mainActiveSkillCalcs = 1,
                gemList = { grantedInst },
                displaySkillList = {},
                displaySkillListCalcs = {},
            }
            table.insert(skillsTab.socketGroupList, gGrp)
            skillsTab:ProcessSocketGroup(gGrp)
            return gGrp, nil, (effCnt > 1), #skillsTab.socketGroupList
        end

        local mainGem = makeGemInstance(activeName, gemLevel, gemQuality, true)
        if not mainGem then
            return nil, "Active skill gem not found: " .. tostring(activeName), false, 1
        end
        if skillCount and skillCount > 1 then
            mainGem.count = skillCount
        end
        if stageCount and stageCount > 0 then
            mainGem.skillStageCount = stageCount
        end
        table.insert(gemList, mainGem)

        local hasMirageOrSec = (skillCount ~= nil and skillCount > 1)
        if sups then
            for _, supName in ipairs(sups) do
                local sg = makeGemInstance(supName, gemLevel, gemQuality, false)
                if sg then
                    table.insert(gemList, sg)
                    local low = sg.nameSpec:lower()
                    if low:find("mirage") or (sg.gemData and sg.gemData.secondaryGrantedEffect) then
                        hasMirageOrSec = true
                    end
                end
            end
        end

        local idxUse = (activeIdx and activeIdx >= 1) and activeIdx or 1
        local isGuardGrp = false
        local isCwdtGrp = false
        if not includeFull then
            local mGe = mainGem.gemData and mainGem.gemData.grantedEffect
            if mGe and mGe.skillTypes and SkillType and SkillType.Guard and mGe.skillTypes[SkillType.Guard] then
                isGuardGrp = true
            end
            for i = 2, #gemList do
                local sGe = gemList[i].gemData and gemList[i].gemData.grantedEffect
                if sGe and (sGe.id == "SupportCastWhenDamageTaken" or (gemList[i].nameSpec or ""):lower():find("cast when damage taken", 1, true)) then
                    isCwdtGrp = true
                    break
                end
            end
        end
        local grp = {
            -- Keep Guard skills unticked during PoB eval so PoB never fake-inflates one-shot Max-Hit / EHP at 100% uptime!
            -- Realistic CWDT + Guard levels & analytical CDR-aware uptime are solved automatically.
            enabled = not isGuardGrp,
            includeInFullDPS = includeFull == true,
            slot = targetSlot,
            label = isGuardGrp and "Auto Guard (Unticked for Honest Max-Hit)" or nil,
            mainActiveSkill = idxUse,
            mainActiveSkillCalcs = idxUse,
            gemList = gemList,
            displaySkillList = {},
            displaySkillListCalcs = {},
            _isGuardGroup = isGuardGrp,
            _isCwdtGroup = isCwdtGrp,
        }
        table.insert(skillsTab.socketGroupList, grp)
        skillsTab:ProcessSocketGroup(grp)
        markSlotUsed(targetSlot, #gemList)
        if #grp.displaySkillList > 1 then
            hasMirageOrSec = true
            if idxUse > #grp.displaySkillList then
                grp.mainActiveSkill = 1
                grp.mainActiveSkillCalcs = 1
            end
        end
        return grp, nil, hasMirageOrSec, #skillsTab.socketGroupList
    end

    local useMainSlot = (mainSlot and mainSlot ~= "") and mainSlot or "Body Armour"
    local effGrantedSid = grantedSkillId
    local effGrantedLvl = grantedSkillLevel
    if IMPORTED_MODE and (not effGrantedSid or effGrantedSid == "") and IMPORTED_GRANTED_SKILL_ID ~= "" then
        effGrantedSid = IMPORTED_GRANTED_SKILL_ID
        effGrantedLvl = IMPORTED_GRANTED_SKILL_LEVEL
    end

    local hasSecondary = secondaryGroups and #secondaryGroups > 0
    local mainGrp, err, needsFullDps, mainGroupIndex = buildGroup(skillGemName, supportGemNames, useMainSlot, true, mainStageCount, mainSkillCount, mainActiveIdx, effGrantedSid, effGrantedLvl)
    if not mainGrp then
        return false, err, false
    end

    if hasSecondary then
        for _, sg in ipairs(secondaryGroups) do
            if sg and sg.SkillGemName and sg.SkillGemName ~= "" then
                local incFull = (sg.IncludeInFullDPS ~= false)
                if incFull then needsFullDps = true end
                local sgSlot = sg.Slot or "Helmet"
                local needS = 1 + (sg.SupportGemNames and #sg.SupportGemNames or 0)
                local remCap = getEquippedSlotSocketCap(sgSlot) - (slotSocketsUsed[sgSlot] or 0)
                if remCap < needS then
                    local altSl = findFreeSlotForGems(needS, { "Helmet", "Gloves", "Boots", "Weapon 2", "Weapon 1" })
                    if altSl then sgSlot = altSl end
                end
                buildGroup(sg.SkillGemName, sg.SupportGemNames, sgSlot, incFull, 0, sg.SkillCount or 1, 1)
            end
        end
    end

    -- In Imported Character mode, re-attach all imported utility/aura/curse groups so buffs stay active!
    if IMPORTED_MODE and #IMPORTED_UTILITY_GROUPS > 0 then
        for _, utilGrp in ipairs(IMPORTED_UTILITY_GROUPS) do
            utilGrp.includeInFullDPS = (utilGrp._preserveFullDPS == true)
            if utilGrp.includeInFullDPS then needsFullDps = true end
            table.insert(skillsTab.socketGroupList, utilGrp)
        end
    elseif not IMPORTED_MODE and auraGemNames and #auraGemNames > 0 then
        -- Attach matrix-solved Aura / Herald utility gems strictly respecting real per-slot socket caps!
        -- Percentage-reservation auras go FIRST into the 4-socket Enlighten group (max 3 auras + Enlighten = 4 sockets);
        -- any remaining auras (e.g. Precision / Clarity / Vitality / 4th aura) split cleanly into a free secondary slot!
        local auraQual = (gearTier and gearTier >= 2) and 20 or 0
        local pctAuras, flatAuras = {}, {}
        for _, aName in ipairs(auraGemNames) do
            local inst = makeGemInstance(aName, gemLevel or 20, auraQual, false)
            if inst then
                local ge = inst.gemData and inst.gemData.grantedEffect
                local maxL = math.min(20, (inst.gemData and inst.gemData.naturalMaxLevel) or 20)
                local ltMax = ge and ge.levels and ge.levels[maxL]
                if ltMax and (tonumber(ltMax.manaReservationFlat) or 0) > 0 then
                    table.insert(flatAuras, inst)
                else
                    table.insert(pctAuras, inst)
                end
            end
        end

        local orderedAuras = {}
        for _, g in ipairs(pctAuras) do table.insert(orderedAuras, g) end
        for _, g in ipairs(flatAuras) do table.insert(orderedAuras, g) end

        if #orderedAuras > 0 then
            local auraSlotOrder = { "Boots", "Gloves", "Helmet", "Weapon 2", "Weapon 1", "Body Armour" }
            local enlLvl = math.min(3, math.floor(tonumber(auraEnlightenLvl) or 0))
            local wantEnl = (enlLvl >= 3 and #pctAuras >= 2)

            local idx = 1
            local grpNum = 0
            while idx <= #orderedAuras do
                local sl, remCap = findFreeSlotForGems(math.min(4, (#orderedAuras - idx + 1) + (grpNum == 0 and wantEnl and 1 or 0)), auraSlotOrder)
                if not sl or remCap <= 0 then break end
                grpNum = grpNum + 1
                local useEnl = (grpNum == 1 and wantEnl and remCap >= 3)
                local maxAurasHere = useEnl and (remCap - 1) or remCap
                local chunk = {}
                for _ = 1, maxAurasHere do
                    if idx > #orderedAuras then break end
                    table.insert(chunk, orderedAuras[idx])
                    idx = idx + 1
                end
                if useEnl and #chunk >= 2 then
                    local enlInst = makeGemInstance("Enlighten Support", 3, 0, false)
                    if enlInst then table.insert(chunk, enlInst) end
                end
                if #chunk > 0 then
                    local auraGrp = {
                        label = (grpNum == 1) and "Auras" or "Auras (Overflow)",
                        enabled = true,
                        includeInFullDPS = false,
                        mainActiveSkill = 1,
                        mainActiveSkillCalcs = 1,
                        slot = sl,
                        gemList = chunk,
                        displaySkillList = {},
                        displaySkillListCalcs = {},
                        _isAuraGroup = true,
                    }
                    table.insert(skillsTab.socketGroupList, auraGrp)
                    skillsTab:ProcessSocketGroup(auraGrp)
                    markSlotUsed(sl, #chunk)
                end
            end
        end
    end

    -- Baseline trigger clock for InbuiltTrigger item-granted main skills (e.g. Starfall [Starcaller], Molten Burst [Ngamahu's Flame]):
    -- During Stage-2a/2b (before Stage-2c optimizes the full 6L Melee Crit driver in Body Armour), PoB's CalcTriggers.lua
    -- needs an active Melee/Attack trigger source to evaluate Starfall's real DPS and rank its 6 support gems accurately!
    if not IMPORTED_MODE and effGrantedSid and effGrantedSid ~= "" then
        local mainGe = data.skills and data.skills[effGrantedSid]
        local mainSt = mainGe and mainGe.skillTypes
        if mainSt and (mainSt[SkillType.InbuiltTrigger] or mainSt[SkillType.Triggered]) then
            local hasDriverSec = false
            for _, grp in ipairs(skillsTab.socketGroupList) do
                local g1 = grp and grp.gemList and grp.gemList[1]
                local ge1 = g1 and g1.gemData and g1.gemData.grantedEffect
                local sgt = ge1 and ge1.skillTypes
                if sgt and (sgt[SkillType.Attack] or sgt[SkillType.Melee]) and not ge1.support then
                    hasDriverSec = true
                    break
                end
            end
            if not hasDriverSec and (slotSocketsUsed["Body Armour"] or 0) == 0 then
                local drvGem = makeGemInstance("Cyclone", gemLevel or 20, gemQuality or 20, true)
                if drvGem then
                    local drvList = { drvGem }
                    for _, sName in ipairs({ "Faster Attacks Support", "Increased Critical Strikes Support" }) do
                        local sg = makeGemInstance(sName, gemLevel or 20, gemQuality or 20, false)
                        if sg then table.insert(drvList, sg) end
                    end
                    local drvGrp = {
                        label = "Trigger Clock (Stage 2b)",
                        enabled = true,
                        includeInFullDPS = false,
                        mainActiveSkill = 1,
                        mainActiveSkillCalcs = 1,
                        slot = "Body Armour",
                        gemList = drvList,
                        displaySkillList = {},
                        displaySkillListCalcs = {},
                    }
                    table.insert(skillsTab.socketGroupList, drvGrp)
                    skillsTab:ProcessSocketGroup(drvGrp)
                    markSlotUsed("Body Armour", #drvList)
                end
            end
        end
    end

    -- Auto-attach item-granted & passive-node-granted damaging/triggered skills (ZERO hardcoding!):
    -- When any build equips a trigger/skill-granting unique (e.g. Starcaller -> Starfall, Ngamahu's Flame -> Molten Burst)
    -- or allocates a skill-granting Ascendancy/Passive node (e.g. Reliquarian: Starcaller), PoB natively triggers & sums it in FullDPS!
    if not IMPORTED_MODE then
        local existingGrantedSids = {}
        if effGrantedSid and effGrantedSid ~= "" then
            existingGrantedSids[effGrantedSid] = true
        end
        local function maybeAttachGrantedSkill(sid, gLvl, srcTag, srcItem, srcNode, targetSlot, gsMeta)
            if not sid or sid == "" or existingGrantedSids[sid] then return end
            local ge = data.skills and data.skills[sid]
            if not ge or ge.support or not ge.name then return end
            local st = ge.skillTypes or {}
            local isAtk = st[SkillType.Attack] == true
            local isSp = st[SkillType.Spell] == true or st[SkillType.AuraAffectsEnemies] == true
            local isDmg = st[SkillType.Damage] == true or isAtk or st[SkillType.DamageOverTime] == true or st[SkillType.CausesBurning] == true
            local isTrig = st[SkillType.InbuiltTrigger] == true or st[SkillType.Triggered] == true or (gsMeta and gsMeta.triggered == true)
            local isSkip = st[SkillType.Guard] or st[SkillType.Curse] or st[SkillType.AppliesCurse] or st[SkillType.Warcry] or (st[SkillType.Travel] and not isDmg) or (st[SkillType.Aura] and not isDmg)
            if isDmg and isTrig and (isAtk or isSp) and not isSkip then
                existingGrantedSids[sid] = true
                local noSups = (gsMeta and gsMeta.noSupports == true) or (srcNode ~= nil)
                local effLvl = (gLvl and gLvl > 0) and gLvl or 20
                local effCnt = 1
                if st[SkillType.Rain] and st[SkillType.Area] and ge.stats and ge.levels then
                    local lvlTbl = ge.levels[effLvl] or ge.levels[20]
                    if lvlTbl then
                        for si, sName in ipairs(ge.stats) do
                            if sName == "base_number_of_projectiles" then
                                local nProj = tonumber(lvlTbl[si]) or 0
                                if nProj >= 8 then
                                    effCnt = math.max(1, math.min(8, math.floor(nProj * 0.22 + 0.5)))
                                end
                                break
                            end
                        end
                    end
                end
                local gInst = {
                    skillId = sid,
                    nameSpec = ge.name,
                    level = effLvl,
                    quality = 0,
                    enabled = true,
                    fromItem = srcItem ~= nil,
                    triggered = gsMeta and gsMeta.triggered or nil,
                    triggerChance = gsMeta and gsMeta.triggerChance or nil,
                    noSupports = noSups or nil,
                    enableGlobal1 = true,
                    enableGlobal2 = true,
                    count = effCnt,
                }
                local gGrp = {
                    enabled = true,
                    includeInFullDPS = true,
                    groupCount = (effCnt > 1) and effCnt or nil,
                    slot = targetSlot,
                    source = srcTag,
                    sourceItem = srcItem,
                    sourceNode = srcNode,
                    noSupports = noSups or nil,
                    mainActiveSkill = 1,
                    mainActiveSkillCalcs = 1,
                    gemList = { gInst },
                    displaySkillList = {},
                    displaySkillListCalcs = {},
                }
                table.insert(skillsTab.socketGroupList, gGrp)
                skillsTab:ProcessSocketGroup(gGrp)
                -- If the granting item's slot has unused sockets (e.g. Starcaller 6S in Weapon 1 while Cyclone is in Body Armour),
                -- auto-socket compatible high-value support gems into that slot using PoB's real displaySkillList[1]!
                local realActive = gGrp.displaySkillList and gGrp.displaySkillList[1]
                if realActive and srcItem ~= nil and not noSups and targetSlot and (slotSocketsUsed[targetSlot] or 0) == 0 then
                    local cap = getEquippedSlotSocketCap(targetSlot)
                    if cap >= 2 then
                        local autoSups = {}
                        local candidatePool = isAtk
                            and { "Elemental Damage with Attacks Support", "Increased Critical Damage Support", "Increased Critical Strikes Support", "Concentrated Effect Support", "Inspiration Support", "Trinity Support", "Volatility Support", "Energy Leech Support", "Elemental Focus Support" }
                            or  { "Increased Critical Damage Support", "Increased Critical Strikes Support", "Concentrated Effect Support", "Inspiration Support", "Elemental Focus Support", "Controlled Destruction Support", "Empower Support", "Added Cold Damage Support", "Added Lightning Damage Support" }
                        for _, sName in ipairs(candidatePool) do
                            if #autoSups >= cap then break end
                            local sg = makeGemInstance(sName, gemLevel or 20, gemQuality or 20, false)
                            if sg and sg.gemData and sg.gemData.grantedEffect then
                                local okSup, canSup = pcall(calcLib.canGrantedEffectSupportActiveSkill, sg.gemData.grantedEffect, realActive)
                                if okSup and canSup then
                                    table.insert(autoSups, sg)
                                end
                            end
                        end
                        if #autoSups > 0 then
                            local supGrp = {
                                enabled = true,
                                includeInFullDPS = false,
                                slot = targetSlot,
                                label = "Auto Supports (" .. tostring(ge.name) .. ")",
                                mainActiveSkill = 1,
                                mainActiveSkillCalcs = 1,
                                gemList = autoSups,
                                displaySkillList = {},
                                displaySkillListCalcs = {},
                            }
                            table.insert(skillsTab.socketGroupList, supGrp)
                            skillsTab:ProcessSocketGroup(supGrp)
                            markSlotUsed(targetSlot, #autoSups)
                        end
                    end
                end
                needsFullDps = true
            end
        end

        if build.itemsTab and build.itemsTab.slots then
            for _, slName in ipairs({ "Weapon 1", "Weapon 2", "Body Armour", "Helmet", "Gloves", "Boots", "Amulet", "Ring 1", "Ring 2", "Belt" }) do
                local slObj = build.itemsTab.slots[slName]
                local it = slObj and build.itemsTab.items[slObj.selItemId]
                if it and it.grantedSkills and #it.grantedSkills > 0 then
                    for _, gs in ipairs(it.grantedSkills) do
                        maybeAttachGrantedSkill(gs.skillId, gs.level, gs.source or it.modSource or ("Item:" .. slName), it, nil, slName, gs)
                    end
                end
            end
        end

        if build.spec and build.spec.allocNodes then
            for nid, nd in pairs(build.spec.allocNodes) do
                if nd and nd.grantedSkills and #nd.grantedSkills > 0 then
                    for _, gs in ipairs(nd.grantedSkills) do
                        maybeAttachGrantedSkill(gs.skillId, gs.level, gs.source or ("Tree:" .. tostring(nid)), nil, nd, nil, gs)
                    end
                elseif nd and nd.modList then
                    for _, m in ipairs(nd.modList) do
                        if type(m) == "table" and m.name == "ExtraSkill" and type(m.value) == "table" and m.value.skillId then
                            maybeAttachGrantedSkill(m.value.skillId, m.value.level, "Tree:" .. tostring(nid), nil, nd, nil, m.value)
                        end
                    end
                end
            end
        end
    end

    build.mainSocketGroup = mainGroupIndex or 1
    return true, nil, needsFullDps
end

local fastCalcOutput -- forward declaration for autoTuneFlatAurasAndCwdt

-- Exact PoB gem attribute requirement helper using PoB's own calcLib.getGemStatRequirement
local function gemFitsAttributes(gemData, level, charStr, charDex, charInt)
    if not gemData or not gemData.grantedEffect then return true end
    local ge = gemData.grantedEffect
    local lvlTbl = ge.levels and ge.levels[level]
    local reqLvl = (lvlTbl and tonumber(lvlTbl.levelRequirement)) or 1
    local isSup = ge.support == true
    local rStr = (gemData.reqStr or 0) > 0 and calcLib.getGemStatRequirement(reqLvl, isSup, gemData.reqStr) or 0
    local rDex = (gemData.reqDex or 0) > 0 and calcLib.getGemStatRequirement(reqLvl, isSup, gemData.reqDex) or 0
    local rInt = (gemData.reqInt or 0) > 0 and calcLib.getGemStatRequirement(reqLvl, isSup, gemData.reqInt) or 0
    return rStr <= (charStr + 1) and rDex <= (charDex + 1) and rInt <= (charInt + 1)
end

-- Data-driven post-pass solving:
--   0. Honest Attribute Deficit Closure & Attack Mana Leech on equipped Baseline Rare gear ONLY
--      (never modifies Uniques; closes red Str/Dex/Int reqs & attack OOM honestly via standard rare suffixes!).
--   1. Honest CWDT + linked Guard/Offering levels scaled to ~28% of HP pool & Str/Int budget using PoB's own CWDT table.
--   2. Highest feasible level in [1..20] for ANY flat-mana reservation aura (Precision, Clarity, Vitality, etc.)
--      across ALL aura groups (primary + overflow) subject to live PoB ManaUnreserved headroom & Str/Dex/Int requirements.
local function autoTuneFlatAurasAndCwdt(out, env, computeFullDps)
    if IMPORTED_MODE or not out or not build.skillsTab or not build.skillsTab.socketGroupList then
        return out, env
    end
    local skillsTab = build.skillsTab
    local itemsTab = build.itemsTab

    -- 0. Close any unmet Str/Dex/Int requirement and continuous Attack mana-leech sustain on Baseline Rare slots ONLY
    if itemsTab and itemsTab.slots and itemsTab.items then
        local needStr = math.max(0, math.ceil((tonumber(out.ReqStr) or 0) - (tonumber(out.Str) or 0)))
        local needDex = math.max(0, math.ceil((tonumber(out.ReqDex) or 0) - (tonumber(out.Dex) or 0)))
        local needInt = math.max(0, math.ceil((tonumber(out.ReqInt) or 0) - (tonumber(out.Int) or 0)))

        local mainSkill = env and env.player and env.player.mainSkill
        local isAtkSkill = (mainSkill and mainSkill.skillFlags and mainSkill.skillFlags.attack) == true
        local hasEB = (tonumber(out.ESCost) or 0) > 0.5
            or (env and env.player and env.player.modDB and env.player.modDB:Flag(nil, "EnergyShieldProtectsMana"))
        local manaCost = tonumber(out.ManaCost) or tonumber(out.ManaPerSecondCost) or 0
        local speed = tonumber(out.Speed) or 1.0
        local lifeCost = tonumber(out.LifeCost) or tonumber(out.LifePerSecondCost) or 0
        local manaSustain = (tonumber(out.NetManaRegen) or tonumber(out.ManaRegenRecovery) or 0) + (tonumber(out.ManaLeechGainRate) or 0)
        local needAtkManaLeech = isAtkSkill and not hasEB and lifeCost < 0.5 and manaCost > 0.5 and (manaCost * speed) > (manaSustain + 2.0)

        if needStr > 0 or needDex > 0 or needInt > 0 or needAtkManaLeech then
            local rareSlotOrder = { "Belt", "Ring 1", "Ring 2", "Amulet", "Gloves", "Helmet", "Boots" }
            local gearChanged = false
            for _, slName in ipairs(rareSlotOrder) do
                if needStr <= 0 and needDex <= 0 and needInt <= 0 and not needAtkManaLeech then break end
                local sl = itemsTab.slots[slName]
                local it = sl and itemsTab.items[sl.selItemId]
                if it and it.rarity == "RARE" and it.raw and it.title
                    and (it.title:find("^Baseline Rare") or it.title:find("^CI ")) then
                    local addLines = {}
                    local function takeAttr(need, statName, alreadyHas)
                        if need <= 0 or alreadyHas then return need end
                        local give = math.min(50, need + 2)
                        table.insert(addLines, string.format("+%d to %s", give, statName))
                        return math.max(0, need - give)
                    end
                    local rawLow = it.raw:lower()
                    needStr = takeAttr(needStr, "Strength", rawLow:find("to strength", 1, true) ~= nil)
                    needDex = takeAttr(needDex, "Dexterity", rawLow:find("to dexterity", 1, true) ~= nil)
                    needInt = takeAttr(needInt, "Intelligence", rawLow:find("to intelligence", 1, true) ~= nil)
                    if needAtkManaLeech and (slName == "Ring 1" or slName == "Ring 2" or slName == "Gloves")
                        and not rawLow:find("leeched as mana", 1, true) then
                        table.insert(addLines, "0.4% of Attack Damage Leeched as Mana")
                        needAtkManaLeech = false
                    end
                    if #addLines > 0 then
                        local newRaw = it.raw .. "\n" .. table.concat(addLines, "\n") .. "\n"
                        local prefix = (slName == "Ring 2") and "ALT" or nil
                        local newIt = getOrCreateItem(newRaw, prefix)
                        if newIt then
                            newIt.id = it.id
                            itemsTab.items[it.id] = newIt
                            gearChanged = true
                        end
                    end
                end
            end
            if gearChanged then
                out, env = fastCalcOutput(nil, computeFullDps)
            end
        end
    end

    local charStr = tonumber(out.Str) or 100
    local charDex = tonumber(out.Dex) or 100
    local charInt = tonumber(out.Int) or 100
    local changedEnabledGroup = false

    -- 1. Realistic CWDT + linked gem leveling (reads PoB's SupportCastWhenDamageTaken levels[L][1] threshold & levels[L][3] maxReqLvl)
    local hpPool = (tonumber(out.Life) or 4000) + (tonumber(out.EnergyShield) or 0)
    local targetCwdtDmg = math.max(528, hpPool * 0.28)
    for _, grp in ipairs(skillsTab.socketGroupList) do
        if grp._isCwdtGroup and grp.gemList and #grp.gemList >= 2 then
            local cwdtGem = nil
            for _, g in ipairs(grp.gemList) do
                local ge = g.gemData and g.gemData.grantedEffect
                if ge and ge.id == "SupportCastWhenDamageTaken" then cwdtGem = g; break end
            end
            if cwdtGem and cwdtGem.gemData and cwdtGem.gemData.grantedEffect and cwdtGem.gemData.grantedEffect.levels then
                local lvls = cwdtGem.gemData.grantedEffect.levels
                local bestCwdt = 1
                for L = 1, 20 do
                    local lt = lvls[L]
                    if lt and (tonumber(lt[1]) or 99999) <= targetCwdtDmg and gemFitsAttributes(cwdtGem.gemData, L, charStr, charDex, charInt) then
                        bestCwdt = L
                    end
                end
                local maxSupReqLvl = (lvls[bestCwdt] and tonumber(lvls[bestCwdt][3])) or 38
                local grpChanged = (cwdtGem.level ~= bestCwdt)
                cwdtGem.level = bestCwdt
                for _, g in ipairs(grp.gemList) do
                    if g ~= cwdtGem and g.gemData and g.gemData.grantedEffect and g.gemData.grantedEffect.levels then
                        local gLvls = g.gemData.grantedEffect.levels
                        local bestG = 1
                        for L = 1, math.min(20, g.gemData.naturalMaxLevel or 20) do
                            local glt = gLvls[L]
                            local reqL = (glt and tonumber(glt.levelRequirement)) or 1
                            if reqL <= maxSupReqLvl and gemFitsAttributes(g.gemData, L, charStr, charDex, charInt) then
                                bestG = L
                            end
                        end
                        if g.level ~= bestG then
                            g.level = bestG
                            grpChanged = true
                        end
                    end
                end
                if grpChanged then
                    skillsTab:ProcessSocketGroup(grp)
                    if grp.enabled then changedEnabledGroup = true end
                end
            end
        end
    end

    -- 2. Data-driven flat-reservation aura leveling for ANY gem with manaReservationFlat > 0 across ALL aura groups!
    local auraGroups = {}
    local flatAuras = {}
    for _, grp in ipairs(skillsTab.socketGroupList) do
        if grp._isAuraGroup and grp.gemList then
            table.insert(auraGroups, grp)
            for _, g in ipairs(grp.gemList) do
                local ge = g.gemData and g.gemData.grantedEffect
                local maxL = math.min(20, (g.gemData and g.gemData.naturalMaxLevel) or 20)
                local ltMax = ge and ge.levels and ge.levels[maxL]
                if ltMax and (tonumber(ltMax.manaReservationFlat) or 0) > 0 then
                    table.insert(flatAuras, { gem = g, ge = ge, maxL = maxL, grp = grp })
                end
            end
        end
    end

    if #flatAuras > 0 then
        local dirtyGroups = {}
        -- First cap each flat aura to the highest level meeting Str/Dex/Int
        for _, fa in ipairs(flatAuras) do
            local attrCap = 1
            for L = 1, fa.maxL do
                if gemFitsAttributes(fa.gem.gemData, L, charStr, charDex, charInt) then
                    attrCap = L
                end
            end
            fa.attrCap = attrCap
            if fa.gem.level > attrCap then
                fa.gem.level = attrCap
                dirtyGroups[fa.grp] = true
            end
        end

        -- Next check mana headroom; step flat auras down only as much as needed to satisfy ManaUnreserved >= neededHeadroom!
        local hasEB = (tonumber(out.ESCost) or 0) > 0.5
            or (env and env.player and env.player.modDB and env.player.modDB:Flag(nil, "EnergyShieldProtectsMana"))
        local skillCost = tonumber(out.ManaCost) or tonumber(out.ManaPerSecondCost) or 0
        local neededHeadroom = hasEB and 0 or math.max(12, math.ceil(skillCost * 1.15))
        local curUnres = tonumber(out.ManaUnreserved) or 0

        if curUnres < neededHeadroom then
            local deficit = neededHeadroom - curUnres
            local effMult = 0.88
            for _, fa in ipairs(flatAuras) do
                if deficit <= 0 then break end
                local curL = fa.gem.level
                local curFlat = (fa.ge.levels[curL] and tonumber(fa.ge.levels[curL].manaReservationFlat)) or 0
                local chosenL = 1
                for L = curL, 1, -1 do
                    local fL = (fa.ge.levels[L] and tonumber(fa.ge.levels[L].manaReservationFlat)) or 0
                    local freed = (curFlat - fL) * effMult
                    if freed >= deficit then
                        chosenL = L
                        break
                    end
                end
                local fChosen = (fa.ge.levels[chosenL] and tonumber(fa.ge.levels[chosenL].manaReservationFlat)) or 0
                deficit = deficit - (curFlat - fChosen) * effMult
                if fa.gem.level ~= chosenL then
                    fa.gem.level = chosenL
                    dirtyGroups[fa.grp] = true
                end
            end
        end

        for grp, _ in pairs(dirtyGroups) do
            skillsTab:ProcessSocketGroup(grp)
            changedEnabledGroup = true
        end
    end

    if changedEnabledGroup then
        out, env = fastCalcOutput(nil, computeFullDps)
        -- Second-pass safety check if exact reservation rounding left ManaUnreserved slightly below headroom
        if #flatAuras > 0 then
            local hasEB = (tonumber(out.ESCost) or 0) > 0.5
                or (env and env.player and env.player.modDB and env.player.modDB:Flag(nil, "EnergyShieldProtectsMana"))
            local skillCost = tonumber(out.ManaCost) or tonumber(out.ManaPerSecondCost) or 0
            local neededHeadroom = hasEB and 0 or math.max(12, math.ceil(skillCost * 1.15))
            local curUnres = tonumber(out.ManaUnreserved) or 0
            if curUnres < neededHeadroom then
                local deficit = neededHeadroom - curUnres
                local steppedGrp = nil
                for _, fa in ipairs(flatAuras) do
                    local g = fa.gem
                    local ge = fa.ge
                    local curL = g.level or 1
                    local curFlat = ge and ge.levels and ge.levels[curL] and tonumber(ge.levels[curL].manaReservationFlat) or 0
                    if curFlat > 0 and curL > 1 then
                        local nextL = 1
                        for L = curL - 1, 1, -1 do
                            local fL = (ge.levels[L] and tonumber(ge.levels[L].manaReservationFlat)) or 0
                            if (curFlat - fL) * 0.72 >= deficit then
                                nextL = L
                                break
                            end
                        end
                        g.level = nextL
                        steppedGrp = fa.grp
                        break
                    end
                end
                if steppedGrp then
                    skillsTab:ProcessSocketGroup(steppedGrp)
                    out, env = fastCalcOutput(nil, computeFullDps)
                end
            end
        end
    end
    return out, env
end

local function setupMainSkill(skillGemName, supportGemNames, gemLevel, gemQuality)
    local ok, err, needsFull = setupSkillGroups(skillGemName, supportGemNames, gemLevel, gemQuality, "Body Armour", nil)
    return ok, err, needsFull
end

-- Fast single-pass PoB calculation via calcs.initEnv("CALCULATOR") + calcs.perform(env).
-- When multi-link FullDPS, Mirage Archer, or Shockwave/Void Shockwave is present, runs PoB's native
-- calcs.calcFullDPS reusing the already-built cachedPlayerDB/EnemyDB/MinionDB in the same Lua call!
fastCalcOutput = function(override, computeFullDps, specEnv)
    local calcs = build.calcsTab.calcs
    local env, cachedPlayerDB, cachedEnemyDB, cachedMinionDB = calcs.initEnv(build, "CALCULATOR", override, specEnv)
    env.triggerSourceCache = { }
    calcs.perform(env)
    local out = env.player.output or {}

    -- Generic physical legality clamp for multi-stage reservation skills (zero hardcoded skill names!):
    -- When PoB's default max stage count causes total Life reservation >= 100% (e.g. support cost/reservation
    -- multipliers pushing a channelling reservation skill past 100% Life), compute the highest physically
    -- feasible stage count (< 100% Life reserved) directly from PoB's own per-stage reservation telemetry.
    local ms = env and env.player and env.player.mainSkill
    local msSrc = ms and ms.activeEffect and ms.activeEffect.srcInstance
    local msTypes = ms and ms.skillTypes
    local msFlags = ms and ms.skillFlags
    if ms and msSrc and msFlags and msFlags.multiStage and msTypes and SkillType.HasReservation and msTypes[SkillType.HasReservation]
        and (not msSrc.skillStageCount or msSrc.skillStageCount <= 0)
        and (tonumber(out.LifeReservedPercent) or 0) >= 100 then
        local skResPct = tonumber(ms.skillData and ms.skillData.LifeReservedPercent) or 0
        local stagesUsed = (tonumber(ms.activeStageCount) or 0) + 1
        if skResPct > 0 and stagesUsed > 1 then
            local perStagePct = skResPct / stagesUsed
            local totalResPct = tonumber(env.player.reserved_LifePercent) or skResPct
            local otherResPct = math.max(0, totalResPct - skResPct)
            local maxLegalStages = math.max(1, math.floor((99.9 - otherResPct) / perStagePct))
            if maxLegalStages < stagesUsed then
                msSrc.skillStageCount = maxLegalStages
                env, cachedPlayerDB, cachedEnemyDB, cachedMinionDB = calcs.initEnv(build, "CALCULATOR", override, specEnv)
                env.triggerSourceCache = { }
                calcs.perform(env)
                out = env.player.output or {}
            end
        end
    end

    -- Generic Little's Law steady-state active instance count (zero hardcoded skill names!):
    -- Uses PoB's own ActiveTotemLimit, BrandsAttachedLimit, and ActiveMinionLimit bounded by
    -- steady-state deploy rate * duration so native totems, ballistas, brands, and minions
    -- report honest multi-instance FullDPS matching PoB's Skills tab Count field.
    if not IMPORTED_MODE and ms and msSrc and msFlags and (tonumber(msSrc.count) or 1) <= 1 then
        local steadyCount = 1
        if msFlags.totem then
            local lim = math.floor(tonumber(out.ActiveTotemLimit) or 1)
            if lim > 1 then
                local dur = tonumber(out.Duration) or 8.0
                local rate = tonumber(out.Speed) or 1.5
                steadyCount = (dur > 0) and math.max(1, math.min(lim, math.floor(rate * dur))) or lim
            end
        elseif msFlags.brand then
            local attLim = math.max(1, math.floor(tonumber(ms.skillModList and ms.skillModList:Sum("BASE", ms.skillCfg, "BrandsAttachedLimit")) or 1))
            if attLim > 1 then steadyCount = attLim end
        elseif msFlags.minion then
            local lim = math.floor(tonumber(out.ActiveMinionLimit) or 1)
            if lim > 1 then
                local dur = tonumber(out.Duration) or 0
                local rate = tonumber(out.Speed) or 1.5
                steadyCount = (dur > 0) and math.max(1, math.min(lim, math.floor(rate * dur * 0.85))) or lim
            end
        end
        if steadyCount > 1 then
            msSrc.count = steadyCount
            computeFullDps = true
        end
    end

    if computeFullDps then
        local fullDPS = calcs.calcFullDPS(build, "CALCULATOR", override or {}, {
            cachedPlayerDB = cachedPlayerDB,
            cachedEnemyDB = cachedEnemyDB,
            cachedMinionDB = cachedMinionDB,
            env = nil,
            triggerSourceCache = env.triggerSourceCache
        })
        if fullDPS and fullDPS.skills and #fullDPS.skills > 0 then
            out.FullDPS = fullDPS.combinedDPS
            out.SkillDPS = fullDPS.skills
        end
    end
    return out, env, cachedPlayerDB, cachedEnemyDB, cachedMinionDB
end

local function extractMetrics(out, env)
    local fire = tonumber(out.FireResist) or 0
    local cold = tonumber(out.ColdResist) or 0
    local light = tonumber(out.LightningResist) or 0
    local fullDps = tonumber(out.FullDPS) or 0
    local minionDps = (out.Minion and (tonumber(out.Minion.CombinedDPS) or tonumber(out.Minion.TotalDPS))) or 0
    local singleDps = math.max(tonumber(out.CombinedDPS) or tonumber(out.TotalDPS) or 0, minionDps)
    local effectiveCombined = fullDps > singleDps and fullDps or singleDps

    local breakdown = {}
    if type(out.SkillDPS) == "table" and #out.SkillDPS > 0 then
        for _, sk in ipairs(out.SkillDPS) do
            if type(sk) == "table" and sk.name and (tonumber(sk.dps) or 0) > 0 then
                local cnt = math.max(1, math.floor(tonumber(sk.count) or 1))
                local totalSkDps = (tonumber(sk.dps) or 0) * cnt
                table.insert(breakdown, {
                    Name = tostring(sk.name),
                    Dps = totalSkDps,
                    Count = cnt,
                    Trigger = sk.trigger and tostring(sk.trigger) or ""
                })
            end
        end
    end
    if #breakdown == 0 and effectiveCombined > 0 then
        local ms = env and env.player and env.player.mainSkill
        local msName = (ms and ms.activeEffect and ms.activeEffect.grantedEffect and ms.activeEffect.grantedEffect.name) or "Main Skill"
        local msCnt = math.max(1, math.floor(tonumber(ms and ms.activeEffect and ms.activeEffect.srcInstance and ms.activeEffect.srcInstance.count) or 1))
        table.insert(breakdown, {
            Name = tostring(msName),
            Dps = effectiveCombined,
            Count = msCnt,
            Trigger = ""
        })
    end

    local physMaxHit = tonumber(out.PhysicalMaximumHitTaken) or 0
    local fireMaxHit = tonumber(out.FireMaximumHitTaken) or 0
    local coldMaxHit = tonumber(out.ColdMaximumHitTaken) or 0
    local lightMaxHit = tonumber(out.LightningMaximumHitTaken) or 0
    local eleMaxHit = math.min(fireMaxHit, coldMaxHit, lightMaxHit)

    -- Real PoB Screen Clear / Coverage & Trigger telemetry
    local aoeRadiusM = tonumber(out.AreaOfEffectRadiusMetres) or 0
    if aoeRadiusM <= 0 and tonumber(out.AreaOfEffectRadius) then
        aoeRadiusM = (tonumber(out.AreaOfEffectRadius) or 0) / 10.0
    end
    local projCount = tonumber(out.ProjectileCount) or 0
    local chainCount = tonumber(out.ChainCountMax) or tonumber(out.ChainCount) or 0
    local pierceCount = tonumber(out.PierceCount) or 0
    local forkCount = tonumber(out.ForkCount) or 0
    local splitCount = tonumber(out.SplitCount) or 0
    local strikeTargets = tonumber(out.AdditionalStrikeTargets) or 0
    if env and env.player and env.player.mainSkill and env.player.mainSkill.skillModList then
        local sml = env.player.mainSkill.skillModList
        if projCount <= 0 then
            projCount = tonumber(sml:Sum("BASE", env.player.mainSkill.skillCfg, "ProjectileCount")) or 0
        end
        if chainCount <= 0 then
            chainCount = tonumber(sml:Sum("BASE", env.player.mainSkill.skillCfg, "ChainCountMax")) or 0
        end
        if pierceCount <= 0 then
            pierceCount = tonumber(sml:Sum("BASE", env.player.mainSkill.skillCfg, "PierceCount")) or 0
        end
        if strikeTargets <= 0 then
            strikeTargets = tonumber(sml:Sum("BASE", env.player.mainSkill.skillCfg, "AdditionalStrikeTargets")) or 0
        end
    end

    return {
        CombinedDps = effectiveCombined,
        TotalDps = tonumber(out.TotalDPS) or 0,
        FullDps = fullDps,
        AverageDamage = tonumber(out.AverageDamage) or 0,
        Speed = tonumber(out.Speed) or 0,
        CritChance = tonumber(out.CritChance) or 0,
        CritMultiplier = tonumber(out.CritMultiplier) or 0,
        HitChance = tonumber(out.HitChance) or 100,
        Life = tonumber(out.Life) or 0,
        LifeUnreserved = tonumber(out.LifeUnreserved) or tonumber(out.Life) or 0,
        EnergyShield = tonumber(out.EnergyShield) or 0,
        Ward = tonumber(out.Ward) or 0,
        FireResist = fire,
        ColdResist = cold,
        LightningResist = light,
        ChaosResist = tonumber(out.ChaosResist) or 0,
        EffectiveHealthPool = tonumber(out.TotalEHP) or 0,
        PhysMaxHit = physMaxHit,
        EleMaxHit = eleMaxHit,
        ChaosMaxHit = tonumber(out.ChaosMaximumHitTaken) or 0,
        SpellSuppressChance = tonumber(out.SpellSuppressionChance) or 0,
        ManaCost = tonumber(out.ManaCost) or tonumber(out.ManaPerSecondCost) or 0,
        LifeCost = tonumber(out.LifeCost) or tonumber(out.LifePerSecondCost) or 0,
        EsCost = tonumber(out.ESCost) or tonumber(out.ESPerSecondCost) or 0,
        EsRecovery = (tonumber(out.EnergyShieldRegenRecovery) or 0) + (tonumber(out.EnergyShieldLeechGainRate) or 0),
        ManaUnreserved = tonumber(out.ManaUnreserved) or 0,
        NetManaRegen = tonumber(out.NetManaRegen) or tonumber(out.ManaRegenRecovery) or 0,
        ManaLeechGainRate = tonumber(out.ManaLeechGainRate) or 0,
        LifeRegenRecovery = tonumber(out.LifeRegenRecovery) or 0,
        NetLifeRegen = tonumber(out.NetLifeRegen) or tonumber(out.LifeRegenRecovery) or 0,
        LifeLeechGainRate = tonumber(out.LifeLeechGainRate) or 0,
        NetEsRegen = tonumber(out.NetEnergyShieldRegen) or tonumber(out.EnergyShieldRegenRecovery) or 0,
        EsLeechGainRate = tonumber(out.EnergyShieldLeechGainRate) or 0,
        EsRecharge = tonumber(out.EnergyShieldRecharge) or 0,
        BlockChance = tonumber(out.BlockChance) or 0,
        SpellBlockChance = tonumber(out.SpellBlockChance) or 0,
        LifeOnBlock = tonumber(out.LifeOnBlock) or 0,
        EsOnBlock = tonumber(out.EnergyShieldOnBlock) or 0,
        LifeRecoup = tonumber(out.LifeRecoup) or 0,
        EsRecoup = tonumber(out.EnergyShieldRecoup) or 0,
        MovementSpeedMod = tonumber(out.EffectiveMovementSpeedMod) or tonumber(out.MovementSpeedMod) or 1.0,
        ActiveBrandLimit = tonumber(out.ActiveBrandLimit) or 0,
        ActiveTotemLimit = tonumber(out.ActiveTotemLimit) or 0,
        ActiveTrapLimit = tonumber(out.ActiveTrapLimit) or 0,
        ActiveMineLimit = tonumber(out.ActiveMineLimit) or 0,
        ActiveMinionLimit = tonumber(out.ActiveMinionLimit) or 0,
        MinionCombinedDps = (out.Minion and (tonumber(out.Minion.CombinedDPS) or tonumber(out.Minion.TotalDPS))) or 0,
        FreezeAvoidChance = tonumber(out.FreezeAvoidChance) or 0,
        ShockAvoidChance = tonumber(out.ShockAvoidChance) or 0,
        IgniteAvoidChance = tonumber(out.IgniteAvoidChance) or 0,
        ChillAvoidChance = tonumber(out.ChillAvoidChance) or 0,
        StunAvoidChance = tonumber(out.StunAvoidChance) or 0,
        CorruptedBloodImmune = out.CorruptedBloodImmunity == true,
        BleedAvoidChance = tonumber(out.BleedAvoidChance) or 0,
        PoisonAvoidChance = tonumber(out.PoisonAvoidChance) or 0,
        BrandAttachmentRange = tonumber(out.BrandAttachmentRangeMetre) or 0,
        Str = tonumber(out.Str) or 0,
        Dex = tonumber(out.Dex) or 0,
        Int = tonumber(out.Int) or 0,
        ReqStr = tonumber(out.ReqStr) or 0,
        ReqDex = tonumber(out.ReqDex) or 0,
        ReqInt = tonumber(out.ReqInt) or 0,
        AreaOfEffectRadius = aoeRadiusM,
        ProjectileCount = projCount,
        ChainCount = chainCount,
        PierceCount = pierceCount,
        ForkCount = forkCount,
        SplitCount = splitCount,
        StrikeTargets = strikeTargets,
        SkillCooldown = tonumber(out.SkillCooldown) or 0,
        TriggerRate = tonumber(out.SkillTriggerRate_used) or tonumber(out.TriggerRateCap) or 0,
        SkillDpsBreakdown = breakdown,
        AuraGemLevels = (function()
            local lvls = {}
            if build.skillsTab and build.skillsTab.socketGroupList then
                for _, grp in ipairs(build.skillsTab.socketGroupList) do
                    if grp._isAuraGroup and grp.gemList then
                        for _, g in ipairs(grp.gemList) do
                            if g.nameSpec and g.level then lvls[g.nameSpec] = g.level end
                        end
                    end
                end
            end
            return lvls
        end)(),
        GuardUptimePct = (function()
            if not build.skillsTab or not build.skillsTab.socketGroupList then return 0 end
            local cdrInc = (env and env.player and env.player.modDB and env.player.modDB:Sum("INC", nil, "CooldownRecovery")) or 0
            local durInc = (env and env.player and env.player.modDB and env.player.modDB:Sum("INC", nil, "Duration")) or 0
            local bestUp = 0
            for _, grp in ipairs(build.skillsTab.socketGroupList) do
                if grp._isGuardGroup and grp.gemList and grp.gemList[1] then
                    local g = grp.gemList[1]
                    local ge = g.gemData and g.gemData.grantedEffect
                    local lt = ge and ge.levels and ge.levels[g.level or 1]
                    local cd = (lt and tonumber(lt.cooldown)) or 4.0
                    local dur = 3.0
                    if ge and ge.constantStats then
                        for _, cs in ipairs(ge.constantStats) do
                            if cs[1] == "base_skill_effect_duration" and tonumber(cs[2]) then
                                dur = tonumber(cs[2]) / 1000.0
                                break
                            end
                        end
                    end
                    local effDur = dur * math.max(0.2, 1.0 + durInc / 100.0)
                    local effCd = cd / math.max(0.5, 1.0 + cdrInc / 100.0)
                    local up = (effDur / (effDur + effCd)) * 100.0
                    if up > bestUp then bestUp = up end
                end
            end
            return math.floor(bestUp * 10 + 0.5) / 10
        end)(),
    }
end

local function handleEval(req)
    local isExport = req.IncludeExportCode == true
    local hasTree = applySolvedTree(req.SolvedTree, isExport)
    applyBaselineConfig(req.Baseline, hasTree, req.SolvedTree, req.EquippedUniqueRawBySlot)
    local equipMap = req.EquippedUniqueRawBySlot or {}
    local useMainSlot = req.MainSkillSlot
    if req.GrantedByUniqueName and req.GrantedByUniqueName ~= "" then
        local uInfo = getUniqueCatalogInfo(req.GrantedByUniqueName)
        if uInfo then
            if not equipMap[uInfo.slot] or equipMap[uInfo.slot] == "" then
                local copyMap = {}
                for k, v in pairs(equipMap) do copyMap[k] = v end
                copyMap[uInfo.slot] = uInfo.raw
                equipMap = copyMap
            end
            -- Item-granted skills MUST live in the granting item's slot (e.g. Body Armour for Death's Oath, Weapon 1 for Whispering Ice)
            useMainSlot = uInfo.slot
        end
    end

    local gearTier = (req.Baseline and req.Baseline.GearTier) or 1
    clearAndEquipItems(equipMap, req.WeaponBaseCategory, req.UseTwoHandBaseline, gearTier, req.SolvedTree, isExport, req.OffhandMode)

    local gemLvl = (req.Baseline and req.Baseline.GemLevel) or 20
    local gemQual = (req.Baseline and req.Baseline.GemQuality) or 20
    local auraNames = req.SolvedTree and req.SolvedTree.AuraGemNames or nil
    local auraEnlLvl = req.SolvedTree and req.SolvedTree.AuraEnlightenLevel or 0
    local ok, err, needsFull = setupSkillGroups(
        req.SkillGemName, req.SupportGemNames, gemLvl, gemQual,
        useMainSlot, req.SecondaryGroups, auraNames,
        req.MainSkillStageCount, req.MainSkillCount, req.MainActiveSkillIndex, auraEnlLvl, gearTier,
        req.GrantedSkillId, req.GrantedSkillLevel)
    if not ok then
        return { Success = false, Error = err }
    end

    local fullFlag = needsFull or req.UseFullDps == true
    local out, env = fastCalcOutput(nil, fullFlag)
    out, env = autoTuneFlatAurasAndCwdt(out, env, fullFlag)

    local xmlOut = nil
    if req.IncludeExportCode then
        -- Full BuildOutput AFTER auto-leveling flat auras & CWDT so exported PoB XML carries exact solved levels!
        build.calcsTab:BuildOutput()
        out = build.calcsTab.mainOutput or out
        env = build.calcsTab.mainEnv or env
        xmlOut = build:SaveDB("PoEDrafter")
    end

    local validSupports = {}
    local mainSkill = env and env.player and env.player.mainSkill
    if mainSkill and mainSkill.effectList then
        for i = 2, #mainSkill.effectList do
            local eff = mainSkill.effectList[i]
            if eff and eff.grantedEffect and eff.grantedEffect.name then
                table.insert(validSupports, eff.grantedEffect.name)
            end
        end
    end

    local m = extractMetrics(out, env)
    m.Success = true
    m.ValidSupportNames = validSupports
    m.ExportXml = xmlOut
    return m
end

-- Single-call batched support screener: equips skill once, discovers compatible supports,
-- and scores all candidate supports in-place inside LuaJIT with zero per-gem JSON/FFI overhead!
local function handleBatchScreenSupports(req)
    applyBaselineConfig(req.Baseline)
    clearAndEquipItems(req.EquippedUniqueRawBySlot, req.WeaponBaseCategory, req.UseTwoHandBaseline)

    local gemLvl = (req.Baseline and req.Baseline.GemLevel) or 20
    local gemQual = (req.Baseline and req.Baseline.GemQuality) or 20
    local ok, err = setupMainSkill(req.SkillGemName, {}, gemLvl, gemQual)
    if not ok then
        return { Success = false, Error = err, BaseDps = 0, Scores = {} }
    end

    local baseOut, baseEnv = fastCalcOutput(nil)
    local baseDps = tonumber(baseOut.CombinedDPS) or tonumber(baseOut.TotalDPS) or 0
    if baseDps < 500 then
        return { Success = true, BaseDps = baseDps, Scores = {} }
    end

    local mainSkill = baseEnv and baseEnv.player and baseEnv.player.mainSkill
    if not mainSkill then
        return { Success = true, BaseDps = baseDps, Scores = {} }
    end

    local w1 = build.itemsTab.slots["Weapon 1"] and build.itemsTab.items[build.itemsTab.slots["Weapon 1"].selItemId]
    local w1Type = w1 and w1.base and w1.base.type or nil

    -- Build candidate list (either caller-supplied shortlist or all PoB-compatible supports)
    local excludeSet = {}
    if req.ExcludeNames then
        for _, n in ipairs(req.ExcludeNames) do excludeSet[n:lower()] = true end
    end
    local excludeAwakened = req.ExcludeAwakened == true
    local excludeExceptional = req.ExcludeExceptional ~= false

    local candidates = {}
    if req.CandidateSupports and #req.CandidateSupports > 0 then
        for _, sname in ipairs(req.CandidateSupports) do
            local entry = GEM_BY_NAME[sname:lower()]
            if entry and not isDisallowedSupportGem(entry.data, entry.data.grantedEffect) then
                table.insert(candidates, entry)
            end
        end
    else
        local seen = {}
        for gemId, gem in pairs(data.gems) do
            local ge = gem.grantedEffect
            if ge and gem.name and not seen[gem.name] and not isDisallowedSupportGem(gem, ge) then
                local low = gem.name:lower()
                local isAwak = gem.name:find("^Awakened ") ~= nil or ge.plusVersionOf ~= nil
                local isExcep = (gem.tags and gem.tags.exceptional == true) or false
                if not excludeSet[low]
                    and not (excludeAwakened and isAwak)
                    and not (excludeExceptional and isExcep)
                    and not low:find("^cast ")
                    and not low:find("^trigger ") then
                    local weaponOk = true
                    if ge.weaponTypes and w1Type then
                        weaponOk = ge.weaponTypes[w1Type] == true
                    end
                    if weaponOk and calcLib.canGrantedEffectSupportActiveSkill(ge, mainSkill) then
                        seen[gem.name] = true
                        table.insert(candidates, { id = gemId, data = gem })
                    end
                end
            end
        end
    end

    local group = build.skillsTab.socketGroupList[1]
    local scores = {}

    for _, entry in ipairs(candidates) do
        local gd = entry.data
        local useLvl = math.min(gemLvl, gd.naturalMaxLevel or 20)
        group.gemList[2] = {
            gemId = entry.id,
            nameSpec = gd.name,
            gemData = gd,
            level = useLvl,
            quality = gemQual,
            qualityId = "Default",
            enabled = true,
            enableGlobal1 = true,
            enableGlobal2 = true,
            count = 1,
        }
        build.skillsTab:ProcessSocketGroup(group)
        local out = fastCalcOutput(nil)
        local dps = tonumber(out.CombinedDPS) or tonumber(out.TotalDPS) or 0
        local gain = (dps / baseDps - 1.0) * 100.0
        if gain > 1.0 then
            table.insert(scores, { Name = gd.name, Dps = dps, GainPct = gain })
        end
    end
    group.gemList[2] = nil

    table.sort(scores, function(a, b) return a.GainPct > b.GainPct end)
    return { Success = true, BaseDps = baseDps, Scores = scores }
end

-- Single-call batched unique screener: sets up skill + supports ONCE, then tests every candidate
-- unique via PoB's native slot override ({ repSlotName, repItem }) with zero re-equip overhead!
local function handleBatchScreenUniques(req)
    applyBaselineConfig(req.Baseline)
    clearAndEquipItems(req.EquippedUniqueRawBySlot, req.WeaponBaseCategory, req.UseTwoHandBaseline)

    local gemLvl = (req.Baseline and req.Baseline.GemLevel) or 20
    local gemQual = (req.Baseline and req.Baseline.GemQuality) or 20
    local ok, err = setupMainSkill(req.SkillGemName, req.SupportGemNames, gemLvl, gemQual)
    if not ok then
        return { Success = false, Error = err, BaseDps = 0, Results = {} }
    end

    local baseOut = fastCalcOutput(nil)
    local baseMetrics = extractMetrics(baseOut)
    local baseDps = baseMetrics.CombinedDps
    if baseDps < 500 then
        return { Success = true, BaseDps = baseDps, BaseMetrics = baseMetrics, Results = {} }
    end

    local results = {}
    if req.Candidates then
        for _, cand in ipairs(req.Candidates) do
            local item = getOrCreateItem(cand.RawText)
            if item then
                local out = fastCalcOutput({ repSlotName = cand.SlotName, repItem = item })
                local dps = tonumber(out.CombinedDPS) or tonumber(out.TotalDPS) or 0
                local gain = (dps / baseDps - 1.0) * 100.0
                local fire = tonumber(out.FireResist) or 0
                local cold = tonumber(out.ColdResist) or 0
                local light = tonumber(out.LightningResist) or 0
                table.insert(results, {
                    Name = cand.Name,
                    SlotName = cand.SlotName,
                    Dps = dps,
                    GainPct = gain,
                    Life = tonumber(out.Life) or 0,
                    MinEleRes = math.min(fire, cold, light)
                })
            end
        end
    end

    return {
        Success = true,
        BaseDps = baseDps,
        BaseMetrics = baseMetrics,
        Results = results
    }
end

local function handleCompatibleSupports(req)
    applyBaselineConfig(req.Baseline)
    clearAndEquipItems(req.EquippedUniqueRawBySlot, req.WeaponBaseCategory, req.UseTwoHandBaseline)
    local gemLvl = (req.Baseline and req.Baseline.GemLevel) or 20
    local gemQual = (req.Baseline and req.Baseline.GemQuality) or 20

    local ok, err = setupMainSkill(req.SkillGemName, {}, gemLvl, gemQual)
    if not ok then
        return { Success = false, Error = err, Supports = {} }
    end

    local _, env = fastCalcOutput(nil)
    local mainSkill = env and env.player and env.player.mainSkill
    if not mainSkill then
        return { Success = false, Error = "No mainSkill produced", Supports = {} }
    end

    local w1 = build.itemsTab.slots["Weapon 1"] and build.itemsTab.items[build.itemsTab.slots["Weapon 1"].selItemId]
    local w1Type = w1 and w1.base and w1.base.type or nil

    local compat = {}
    local seen = {}
    for _, gem in pairs(data.gems) do
        local ge = gem.grantedEffect
        if ge and gem.name and not seen[gem.name] and not isDisallowedSupportGem(gem, ge) then
            local weaponOk = true
            if ge.weaponTypes and w1Type then
                weaponOk = ge.weaponTypes[w1Type] == true
            end
            if weaponOk and calcLib.canGrantedEffectSupportActiveSkill(ge, mainSkill) then
                seen[gem.name] = true
                table.insert(compat, gem.name)
            end
        end
    end

    return { Success = true, Supports = compat }
end

-- ============================================================================
-- PoB ModList -> Dense Feature Vector Extractor (zero hand-written regex!)
-- Walks PoB's own parsed ModList entries for every support gem and unique item.
-- ============================================================================
local band = bit.band
local bor = bit.bor
local bnot = bit.bnot

local function toU32(x)
    x = tonumber(x) or 0
    if x < 0 then x = x + 4294967296 end
    return x
end

local function safeLogMore(pct)
    local m = 1.0 + (pct / 100.0)
    if m < 0.05 then m = 0.05 end
    return math.log(m)
end

local function newEmptyVec()
    return {
        FlatPhys = 0, FlatFire = 0, FlatCold = 0, FlatLight = 0, FlatChaos = 0,
        IncGeneric = 0, IncPhys = 0, IncFire = 0, IncCold = 0, IncLight = 0, IncChaos = 0, IncEle = 0,
        IncDot = 0, IncPoison = 0, IncIgnite = 0, IncBleed = 0,
        LogMoreHitGeneric = 0, LogMoreHitPhys = 0, LogMoreHitFire = 0, LogMoreHitCold = 0, LogMoreHitLight = 0, LogMoreHitChaos = 0, LogMoreHitEle = 0,
        LogMoreAilmentGeneric = 0, LogMorePoison = 0, LogMoreIgnite = 0, LogMoreBleed = 0,
        PhysToLight = 0, PhysToCold = 0, PhysToFire = 0, PhysToChaos = 0, LightToCold = 0, ColdToFire = 0,
        PhysExtraFire = 0, PhysExtraCold = 0, PhysExtraLight = 0, PhysExtraChaos = 0, EleExtraChaos = 0,
        PoisonChance = 0, IgniteChance = 0, BleedChance = 0, IncAilmentDuration = 0,
        IncSpeed = 0, LogMoreSpeed = 0, FlatCrit = 0, IncCrit = 0, LogMoreCrit = 0, CritMulti = 0,
        PenFire = 0, PenCold = 0, PenLight = 0, PenChaos = 0,
        ImpaleChance = 0, ImpaleEffect = 0, DoubleDamage = 0, GemLevels = 0,
        IncCooldownRecovery = 0, IncAuraEffect = 0, IncAreaOfEffect = 0,
        FlatLife = 0, IncLife = 0, TotalEleRes = 0,
        FlatWard = 0, IncWard = 0, PhysTakenAsEle = 0, LifeRecoup = 0, EsRecoup = 0,
        WeaponPhysAvg = 0, WeaponFireAvg = 0, WeaponColdAvg = 0, WeaponLightAvg = 0, WeaponEleAvg = 0, WeaponChaosAvg = 0, WeaponAps = 0, WeaponCrit = 0,
        Flags = 0
    }
end

local MOD_MODE_STRIP_MASK = bor(ModFlag.Hit or 0, ModFlag.Dot or 0, ModFlag.Ailment or 0, ModFlag.Cast or 0)
local KW_AILMENT_STRIP_MASK = bor(KeywordFlag.Hit or 0, KeywordFlag.Ailment or 0, KeywordFlag.Poison or 0, KeywordFlag.Bleed or 0, KeywordFlag.Ignite or 0)
-- Keep Totem / Trap / Mine playable (MatchesDelta already gates them strictly to skills with those KeywordFlags!)
local NON_PLAYABLE_KW_MASK = bor(
    KeywordFlag.Minion or 0, KeywordFlag.Aura or 0, KeywordFlag.Curse or 0, KeywordFlag.Warcry or 0, KeywordFlag.Vaal or 0
)

local function computeWeaponModFlags(item)
    if not item or not item.base or not item.base.weapon then return 0 end
    local b = item.base
    local t = b.type
    local wf = ModFlag.Weapon or 0
    if t == "One Handed Axe" or t == "Two Handed Axe" then wf = bor(wf, ModFlag.Axe or 0)
    elseif t == "Bow" then wf = bor(wf, ModFlag.Bow or 0)
    elseif t == "Claw" then wf = bor(wf, ModFlag.Claw or 0)
    elseif t == "Dagger" or t == "Rune Dagger" then wf = bor(wf, ModFlag.Dagger or 0)
    elseif t == "One Handed Mace" or t == "Two Handed Mace" or t == "Sceptre" then wf = bor(wf, ModFlag.Mace or 0)
    elseif t == "Staff" or t == "Warstaff" then wf = bor(wf, ModFlag.Staff or 0)
    elseif t == "One Handed Sword" or t == "Two Handed Sword" or t == "Thrusting One Handed Sword" then wf = bor(wf, ModFlag.Sword or 0)
    elseif t == "Wand" then wf = bor(wf, ModFlag.Wand or 0)
    end
    local is2H = b.tags and (b.tags.two_hand_weapon or b.tags.twohand)
    wf = bor(wf, is2H and (ModFlag.Weapon2H or 0) or (ModFlag.Weapon1H or 0))
    local isRanged = (t == "Bow" or t == "Wand")
    wf = bor(wf, isRanged and (ModFlag.WeaponRanged or 0) or (ModFlag.WeaponMelee or 0))
    return wf
end

-- Maps PoB Condition / ActorCondition / EnemyCondition variable names to producer-gated ConditionTokens bits.
-- Returns: (condBit, isAlwaysActive, isSupported). Unknown/unmodeled conditions return (0, false, false).
local COND_VAR_MAP = {
    ["Chilled"] = 1, ["ColdHasDamage"] = 1, ["Frozen"] = 1,
    ["Shocked"] = 2, ["LightningHasDamage"] = 2,
    ["Ignited"] = 4, ["FireHasDamage"] = 4, ["Burning"] = 4,
    ["PhysicalHasDamage"] = 8,
    ["ChaosHasDamage"] = 16,
    ["CriticalStrike"] = 32, ["CritRecently"] = 32,
    ["HitRecently"] = 64, ["Leeching"] = 64, ["LeechingLife"] = 64, ["LeechingEnergyShield"] = 64,
    ["LeechingMana"] = 64, ["FullLife"] = 64, ["FullEnergyShield"] = 32768, ["AffectedByAura"] = 64,
    ["AttackedRecently"] = 64, ["CastSpellRecently"] = 64, ["AtCloseRange"] = 64,
    ["Cursed"] = 128, ["Maimed"] = 64, ["Intimidated"] = 64,
    ["HavePowerCharges"] = 256, ["PowerCharge"] = 256,
    ["HaveFrenzyCharges"] = 512, ["FrenzyCharge"] = 512,
    ["HaveEnduranceCharges"] = 1024, ["EnduranceCharge"] = 1024,
    ["Elusive"] = 2048, ["UsingElusive"] = 2048,
    ["DualWielding"] = 8192,
    ["UsingShield"] = 16384,
    ["LowLife"] = 65536,
    ["UsingStaff"] = 131072,
    ["UsingWand"] = 262144,
    ["Marked"] = 524288,
    ["AffectedByHerald"] = 1048576,
    ["AffectedByArcaneSurge"] = 2097152,
    ["Channelling"] = 4194304,
    ["UsingFlask"] = 8388608, ["UsingLifeFlask"] = 8388608,
    ["BlockedRecently"] = 16777216,
    ["Bleeding"] = 33554432,
    ["Poisoned"] = 67108864,
    ["Lifetap"] = 134217728,
}

local ALWAYS_ACTIVE_COND_VARS = {
    ["{Hand}Attack"] = true, ["MainHandAttack"] = true, ["OffHandAttack"] = true,
    ["RareOrUnique"] = true, ["PinnacleBoss"] = true, ["Effective"] = true,
}

local BILINEAR_STAT_MAP = {
    ["Str"] = "Str", ["Dex"] = "Dex", ["Int"] = "Int", ["Omni"] = "Omni",
    ["EnergyShield"] = "EnergyShield", ["Armour"] = "Armour", ["Evasion"] = "Evasion",
    ["Mana"] = "Mana", ["ManaUnreserved"] = "Mana", ["Life"] = "Life", ["Accuracy"] = "Accuracy",
    ["BlockChance"] = "BlockChance", ["SpellBlockChance"] = "BlockChance",
    ["TotemsSummoned"] = "TotemsSummoned", ["ActiveTotemLimit"] = "TotemsSummoned",
    ["FortificationStacks"] = "Fortification", ["FortificationStacksOver20"] = "Fortification",
}

local BILINEAR_MULT_MAP = {
    ["PowerCharge"] = "PowerCharge", ["PowerChargeMax"] = "PowerCharge",
    ["FrenzyCharge"] = "FrenzyCharge", ["FrenzyChargeMax"] = "FrenzyCharge",
    ["EnduranceCharge"] = "EnduranceCharge", ["EnduranceChargeMax"] = "EnduranceCharge",
    ["ElementalAilmentOnEnemy"] = "AilmentOnEnemy", ["AilmentOnEnemy"] = "AilmentOnEnemy",
    ["Rage"] = "Rage", ["RageEffect"] = "Rage",
    ["Level"] = "Level",
    ["Resonance"] = "Resonance", ["ResonanceCount"] = "Resonance", ["LowestResonance"] = "Resonance",
    ["ElusiveEffect"] = "ElusiveEffect",
    ["AllocatedMasteryType"] = "AllocatedMasteries",
    ["InspirationCharge"] = "InspirationCharge",
    ["Intensity"] = "Intensity",
    ["TraumaStacks"] = "TraumaStacks",
    ["Cruelty"] = "Cruelty",
    ["Herald"] = "Herald",
}

-- Applies a single PoB mod's numeric/flag effect into target vector v.
-- isEnemyMod == true when unwrapped from EnemyModifier / enemy-debuff Aura (fixes self-res-penalty bug!).
local function applyModPayload(v, mod, flags, kw, isEnemyMod)
    local name = mod.name
    local mtype = mod.type
    local val = mod.value

    -- Handle hard anti-synergy & unconditional charge-override FLAG mods
    if mtype == "FLAG" and val ~= false then
        if name == "DealNoElemental" then v.Flags = bor(v.Flags, 1); return true end
        if name == "DealNoPhysical" then v.Flags = bor(v.Flags, 524288); return true end
        if name == "DealNoFire" then
            v.Flags = bor(v.Flags, 1048576)
            v._noEleBits = bor(v._noEleBits or 0, 1)
            if v._noEleBits == 7 then v.Flags = bor(v.Flags, 1) end
            return true
        end
        if name == "DealNoCold" then
            v.Flags = bor(v.Flags, 2097152)
            v._noEleBits = bor(v._noEleBits or 0, 2)
            if v._noEleBits == 7 then v.Flags = bor(v.Flags, 1) end
            return true
        end
        if name == "DealNoLightning" then
            v.Flags = bor(v.Flags, 4194304)
            v._noEleBits = bor(v._noEleBits or 0, 4)
            if v._noEleBits == 7 then v.Flags = bor(v.Flags, 1) end
            return true
        end
        if name == "DealNoNonFire" or name == "KeystoneAvatarOfFire" then v.Flags = bor(v.Flags, 2); return true end
        if name == "NeverCrit" or name == "Condition:NeverCrit" or name == "NoCritMultiplier" then v.Flags = bor(v.Flags, 4); return true end
        if name == "CannotIgnite" or name == "CannotInflictElementalAilments" or name == "CannotShock" or name == "CannotFreeze" or name == "CannotChill" then v.Flags = bor(v.Flags, 8); return true end
        if name == "DealNoChaos" then v.Flags = bor(v.Flags, 16); return true end
        if name == "CannotBeEvaded" then v.Flags = bor(v.Flags, 8388608); return true end
        if name == "CanExplode" then v.Flags = bor(v.Flags, 16777216); return true end
        if name == "TransfigurationOfMind" then v.Flags = bor(v.Flags, 33554432); return true end
        if name == "Condition:CanGainRage" then v.LogMoreHitGeneric = v.LogMoreHitGeneric + safeLogMore(15); return true end
        if name == "Condition:ArcaneSurge" then v.LogMoreHitGeneric = v.LogMoreHitGeneric + safeLogMore(10); v.IncSpeed = v.IncSpeed + 0.10; return true end
        if name == "Condition:DoubledInherentDualWieldingSpeed" then v.LogMoreSpeed = v.LogMoreSpeed + safeLogMore(10); return true end
        if name == "Condition:CanWither" then v.LogMoreHitChaos = v.LogMoreHitChaos + safeLogMore(25); v.LogMorePoison = v.LogMorePoison + safeLogMore(25); return true end
        if name == "Condition:CanBeElusive" then v.Flags = bor(v.Flags, 262144); return true end
        if name == "LightningCanPoison" or name == "ColdCanPoison" or name == "FireCanPoison" then v.Flags = bor(v.Flags, 32); return true end
        if name == "AllDamageCanIgnite" then v.Flags = bor(v.Flags, 64); return true end
        if name == "UsePowerCharges" or name == "HaveMaximumPowerCharges" then v.IncCrit = v.IncCrit + 1.50; return true end
        if name == "UseFrenzyCharges" or name == "HaveMaximumFrenzyCharges" then
            v.LogMoreHitGeneric = v.LogMoreHitGeneric + safeLogMore(12)
            v.LogMoreAilmentGeneric = v.LogMoreAilmentGeneric + safeLogMore(12)
            v.IncSpeed = v.IncSpeed + 0.12
            return true
        end
        if name == "UseEnduranceCharges" or name == "HaveMaximumEnduranceCharges" then v.TotalEleRes = v.TotalEleRes + 36; return true end
        if name == "Battlemage" then v.Flags = bor(v.Flags, 1024); return true end
        if name == "SpellDamageAppliesToAttacks" then v.Flags = bor(v.Flags, 2048); return true end
        if name == "IgnoreElementalResistances" then
            -- Inquisitor Inevitable Judgement: crits ignore boss elemental resistances (~+40% pen on crit)
            v.PenFire = v.PenFire + 0.40; v.PenCold = v.PenCold + 0.40; v.PenLight = v.PenLight + 0.40
            return true
        end
        if name == "InvertElementalResistances" or name == "EnemyElementalResistancesInverted" then
            v.Flags = bor(v.Flags, 16384); return true
        end
        if name == "ProjectilesReturn" or name == "ReturningProjectiles" or name == "ProjectileReturn" then
            v.Flags = bor(v.Flags, 32768); return true
        end
        if name == "ConvertElementalDamageToChaos" or name == "ElementalDamageConvertToChaos" then
            v.Flags = bor(v.Flags, 65536); return true
        end
        if name == "EnemyChaosResistanceIsZero" then
            v.Flags = bor(v.Flags, 131072); return true
        end
        if name == "ElusiveOnCrit" or name == "Condition:Elusive" or name == "Elusive" then
            v.Flags = bor(v.Flags, 262144); return true
        end
        if name == "ShaperOfStorms" or name == "AlwaysShock" then
            v.LogMoreHitGeneric = v.LogMoreHitGeneric + safeLogMore(25)
            v.LogMoreAilmentGeneric = v.LogMoreAilmentGeneric + safeLogMore(25)
            return true
        end
        if name == "ShaperOfFlames" then
            v.Flags = bor(v.Flags, 64)
            v.LogMoreIgnite = v.LogMoreIgnite + safeLogMore(25)
            return true
        end
        if name == "Condition:Tailwind" or name == "Tailwind" then
            v.LogMoreSpeed = v.LogMoreSpeed + safeLogMore(8)
            return true
        end
        if name == "Condition:Onslaught" then
            v.IncSpeed = v.IncSpeed + 0.20
            return true
        end
        if name == "FarShot" then
            v.LogMoreHitGeneric = v.LogMoreHitGeneric + safeLogMore(25)
            return true
        end
        return false
    end

    if type(val) ~= "number" or val == 0 then return false end

    if mtype == "MAX" and name == "OneHandWeaponDamageAppliesToSpells" then
        v.Flags = bor(v.Flags, 4096)
        return true
    end

    -- Enemy debuff mods (unwrapped from EnemyModifier: Yoke of Suffering, Exposure, Aura debuffs!)
    if isEnemyMod then
        if (name == "DamageTaken" or name == "ElementalDamageTaken" or name == "PhysicalDamageTaken" or name == "ChaosDamageTaken") and val > 0 then
            local lm = safeLogMore(val)
            if name == "ElementalDamageTaken" then
                v.LogMoreHitEle = v.LogMoreHitEle + lm
                v.LogMoreIgnite = v.LogMoreIgnite + lm
            elseif name == "PhysicalDamageTaken" then
                v.LogMoreHitPhys = v.LogMoreHitPhys + lm
                v.LogMoreBleed = v.LogMoreBleed + lm
            elseif name == "ChaosDamageTaken" then
                v.LogMoreHitChaos = v.LogMoreHitChaos + lm
                v.LogMorePoison = v.LogMorePoison + lm
            else
                v.LogMoreHitGeneric = v.LogMoreHitGeneric + lm
                v.LogMoreAilmentGeneric = v.LogMoreAilmentGeneric + lm
            end
            return true
        end
        if mtype == "BASE" then
            if name == "FireResist" and val < 0 then v.PenFire = v.PenFire - val / 100.0; return true end
            if name == "ColdResist" and val < 0 then v.PenCold = v.PenCold - val / 100.0; return true end
            if name == "LightningResist" and val < 0 then v.PenLight = v.PenLight - val / 100.0; return true end
            if name == "ChaosResist" and val < 0 then v.PenChaos = v.PenChaos - val / 100.0; return true end
            if name == "ElementalResist" and val < 0 then
                local p = -val / 100.0
                v.PenFire = v.PenFire + p; v.PenCold = v.PenCold + p; v.PenLight = v.PenLight + p
                return true
            end
            if name == "FireExposure" then v.PenFire = v.PenFire + math.abs(val) / 100.0; return true end
            if name == "ColdExposure" then v.PenCold = v.PenCold + math.abs(val) / 100.0; return true end
            if name == "LightningExposure" then v.PenLight = v.PenLight + math.abs(val) / 100.0; return true end
        end
        return false
    end

    if (name == "DamageTaken" or name == "PhysicalDamageTaken" or name == "ElementalDamageTaken") and val > 0 then
        -- Downside self damage taken (e.g. Berserker Aspect of Carnage +10%, Abyssus +40-50%)
        v.Flags = bor(v.Flags, 512)
        return true
    end
    if name == "ActionSpeed" and mtype == "INC" and val > 0 then
        v.LogMoreSpeed = v.LogMoreSpeed + safeLogMore(val)
        return true
    end
    if name == "ProjectileCount" and mtype == "BASE" and val > 0 and band(flags, ModFlag.Projectile) ~= 0 then
        v.LogMoreHitGeneric = v.LogMoreHitGeneric + safeLogMore(math.min(35, val * 14))
        return true
    end

    local isDotOnly = (band(flags, ModFlag.Dot) ~= 0 or band(flags, ModFlag.Ailment) ~= 0) and band(flags, ModFlag.Hit) == 0
    local isHitOnly = band(flags, ModFlag.Hit) ~= 0 and band(flags, ModFlag.Ailment) == 0 and band(flags, ModFlag.Dot) == 0
    local isPoisonKw = band(kw, KeywordFlag.Poison) ~= 0
    local isIgniteKw = band(kw, KeywordFlag.Ignite) ~= 0
    local isBleedKw = band(kw, KeywordFlag.Bleed) ~= 0

    if mtype == "BASE" then
        if name == "PhysicalMin" or name == "PhysicalMax" then v.FlatPhys = v.FlatPhys + val * 0.5; return true end
        if name == "FireMin" or name == "FireMax" then v.FlatFire = v.FlatFire + val * 0.5; return true end
        if name == "ColdMin" or name == "ColdMax" then v.FlatCold = v.FlatCold + val * 0.5; return true end
        if name == "LightningMin" or name == "LightningMax" then v.FlatLight = v.FlatLight + val * 0.5; return true end
        if name == "ChaosMin" or name == "ChaosMax" then v.FlatChaos = v.FlatChaos + val * 0.5; return true end

        if name == "PhysicalDamageConvertToLightning" or name == "SkillPhysicalDamageConvertToLightning" then v.PhysToLight = v.PhysToLight + val / 100.0; return true end
        if name == "PhysicalDamageConvertToCold" or name == "SkillPhysicalDamageConvertToCold" then v.PhysToCold = v.PhysToCold + val / 100.0; return true end
        if name == "PhysicalDamageConvertToFire" or name == "SkillPhysicalDamageConvertToFire" then v.PhysToFire = v.PhysToFire + val / 100.0; return true end
        if name == "PhysicalDamageConvertToChaos" or name == "SkillPhysicalDamageConvertToChaos" then v.PhysToChaos = v.PhysToChaos + val / 100.0; return true end
        if name == "LightningDamageConvertToCold" then v.LightToCold = v.LightToCold + val / 100.0; return true end
        if name == "ColdDamageConvertToFire" then v.ColdToFire = v.ColdToFire + val / 100.0; return true end

        if name == "PhysicalDamageGainAsFire" or name == "PhysicalGainAsFire" then v.PhysExtraFire = v.PhysExtraFire + val / 100.0; return true end
        if name == "PhysicalDamageGainAsCold" or name == "PhysicalGainAsCold" then v.PhysExtraCold = v.PhysExtraCold + val / 100.0; return true end
        if name == "PhysicalDamageGainAsLightning" or name == "PhysicalGainAsLightning" then v.PhysExtraLight = v.PhysExtraLight + val / 100.0; return true end
        if name == "PhysicalDamageGainAsChaos" or name == "PhysicalGainAsChaos" then v.PhysExtraChaos = v.PhysExtraChaos + val / 100.0; return true end
        if name == "PhysicalDamageGainAsRandomElement" then
            local f = val / 300.0
            v.PhysExtraFire = v.PhysExtraFire + f; v.PhysExtraCold = v.PhysExtraCold + f; v.PhysExtraLight = v.PhysExtraLight + f
            return true
        end
        if name == "ElementalDamageGainAsChaos" or name == "ElementalGainAsChaos" or name == "NonChaosDamageGainAsChaos" or name == "NonChaosGainAsChaos" then
            v.EleExtraChaos = v.EleExtraChaos + val / 100.0
            if name == "NonChaosDamageGainAsChaos" or name == "NonChaosGainAsChaos" then
                v.PhysExtraChaos = v.PhysExtraChaos + val / 100.0
            end
            return true
        end
        if name == "ColdDamageGainAsFire" then v.ColdToFire = v.ColdToFire + val / 200.0; return true end

        if name == "PoisonChance" then v.PoisonChance = v.PoisonChance + val / 100.0; return true end
        if name == "EnemyIgniteChance" then v.IgniteChance = v.IgniteChance + val / 100.0; return true end
        if name == "BleedChance" then v.BleedChance = v.BleedChance + val / 100.0; return true end

        if name == "CritChance" then v.FlatCrit = v.FlatCrit + val / 100.0; return true end
        if name == "CritMultiplier" then v.CritMulti = v.CritMulti + val / 100.0; return true end
        if name == "FirePenetration" then v.PenFire = v.PenFire + val / 100.0; return true end
        if name == "ColdPenetration" then v.PenCold = v.PenCold + val / 100.0; return true end
        if name == "LightningPenetration" then v.PenLight = v.PenLight + val / 100.0; return true end
        if name == "ChaosPenetration" then v.PenChaos = v.PenChaos + val / 100.0; return true end
        if name == "ElementalPenetration" then
            local f = val / 100.0
            v.PenFire = v.PenFire + f; v.PenCold = v.PenCold + f; v.PenLight = v.PenLight + f
            return true
        end
        if name == "DotMultiplier" then v.LogMoreAilmentGeneric = v.LogMoreAilmentGeneric + safeLogMore(val * 0.75); return true end
        if name == "FireDotMultiplier" then v.LogMoreIgnite = v.LogMoreIgnite + safeLogMore(val * 0.75); return true end
        if name == "ColdDotMultiplier" then v.LogMoreAilmentGeneric = v.LogMoreAilmentGeneric + safeLogMore(val * 0.75); return true end
        if name == "ChaosDotMultiplier" then v.LogMorePoison = v.LogMorePoison + safeLogMore(val * 0.75); return true end
        if name == "PhysicalDotMultiplier" then v.LogMoreBleed = v.LogMoreBleed + safeLogMore(val * 0.75); return true end
        if name == "ImpaleChance" then v.ImpaleChance = v.ImpaleChance + val / 100.0; return true end
        if name == "DoubleDamageChance" then v.DoubleDamage = v.DoubleDamage + val / 100.0; return true end
        if name == "GemLevel" or name == "SupportedGemProperty" then v.GemLevels = v.GemLevels + val; return true end
        if name == "PowerChargesMax" and val > 0 then v.IncCrit = v.IncCrit + val * 0.50; return true end
        if name == "FrenzyChargesMax" and val > 0 then
            v.LogMoreHitGeneric = v.LogMoreHitGeneric + safeLogMore(val * 4)
            v.LogMoreAilmentGeneric = v.LogMoreAilmentGeneric + safeLogMore(val * 4)
            v.IncSpeed = v.IncSpeed + val * 0.04
            return true
        end
        if name == "EnduranceChargesMax" and val > 0 then v.TotalEleRes = v.TotalEleRes + val * 12; return true end
        if name == "SealCount" and val > 0 then v.LogMoreHitGeneric = v.LogMoreHitGeneric + safeLogMore(math.min(35, val * 10)); return true end
        if (name == "TrapThrowCount" or name == "MineThrowCount") and val > 0 then
            v.IncAreaOfEffect = v.IncAreaOfEffect + val * 0.15
            return true
        end
        if name == "AdditionalStrikeTarget" and val > 0 then v.IncAreaOfEffect = v.IncAreaOfEffect + val * 0.25; return true end
        if name == "ForkCountMax" and val > 0 then v.IncAreaOfEffect = v.IncAreaOfEffect + val * 0.20; return true end
        if name == "Life" then v.FlatLife = v.FlatLife + val; return true end
        if name == "Ward" then v.FlatWard = v.FlatWard + val; return true end
        if name == "PhysicalDamageTakenAsFire" or name == "PhysicalDamageTakenAsCold" or name == "PhysicalDamageTakenAsLightning" or name == "PhysicalDamageTakenAsChaos"
            or name == "PhysicalDamageFromHitsTakenAsFire" or name == "PhysicalDamageFromHitsTakenAsCold" or name == "PhysicalDamageFromHitsTakenAsLightning" or name == "PhysicalDamageFromHitsTakenAsChaos" then
            v.PhysTakenAsEle = v.PhysTakenAsEle + val / 100.0; return true
        end
        if name == "LifeRecoup" then v.LifeRecoup = v.LifeRecoup + val / 100.0; return true end
        if name == "EnergyShieldRecoup" then v.EsRecoup = v.EsRecoup + val / 100.0; return true end
        -- Player resistances (including negative self-res penalties on uniques like Lightning Coil / Annihilating Light!)
        if name == "ElementalResist" then v.TotalEleRes = v.TotalEleRes + val * 3.0; return true end
        if name == "FireResist" or name == "ColdResist" or name == "LightningResist" then v.TotalEleRes = v.TotalEleRes + val; return true end
        return false
    end

    if mtype == "INC" then
        local f = val / 100.0
        if name == "Damage" then
            if isPoisonKw then v.IncPoison = v.IncPoison + f
            elseif isIgniteKw then v.IncIgnite = v.IncIgnite + f
            elseif isBleedKw then v.IncBleed = v.IncBleed + f
            elseif isDotOnly then v.IncDot = v.IncDot + f
            else v.IncGeneric = v.IncGeneric + f end
            return true
        end
        if name == "PhysicalDamage" then v.IncPhys = v.IncPhys + f; return true end
        if name == "FireDamage" then v.IncFire = v.IncFire + f; return true end
        if name == "ColdDamage" then v.IncCold = v.IncCold + f; return true end
        if name == "LightningDamage" then v.IncLight = v.IncLight + f; return true end
        if name == "ChaosDamage" then v.IncChaos = v.IncChaos + f; return true end
        if name == "ElementalDamage" then v.IncEle = v.IncEle + f; return true end
        if name == "Speed" or name == "TrapThrowingSpeed" or name == "MineLayingSpeed" or name == "TotemPlacementSpeed" or name == "BrandActivationFrequency" then
            v.IncSpeed = v.IncSpeed + f; return true
        end
        if name == "ActionSpeed" then v.LogMoreSpeed = v.LogMoreSpeed + safeLogMore(val); return true end
        if name == "CooldownRecovery" then v.IncCooldownRecovery = v.IncCooldownRecovery + f; return true end
        if name == "AuraEffect" or name == "NonCurseAuraEffect" then v.IncAuraEffect = v.IncAuraEffect + f; return true end
        if name == "AreaOfEffect" then v.IncAreaOfEffect = v.IncAreaOfEffect + f; return true end
        if name == "CurseEffect" and val > 0 then
            -- Modest conservative curse-effect scaling (bosses have 33% less curse effect, and Inquisitor ignores ele res on crit!)
            local lm = safeLogMore(val * 0.04)
            v.LogMoreHitGeneric = v.LogMoreHitGeneric + lm
            v.LogMoreAilmentGeneric = v.LogMoreAilmentGeneric + lm
            return true
        end
        if name == "FlaskEffect" and val > 0 then v.IncAreaOfEffect = v.IncAreaOfEffect + f * 0.05; return true end
        if name == "MarkEffect" and val > 0 then v.LogMoreHitGeneric = v.LogMoreHitGeneric + safeLogMore(val * 0.22); return true end
        if name == "CritChance" then v.IncCrit = v.IncCrit + f; return true end
        if name == "ImpaleEffect" then v.ImpaleEffect = v.ImpaleEffect + f; return true end
        if name == "EnemyPoisonDuration" or name == "EnemyIgniteDuration" or name == "EnemyBleedDuration" or name == "EnemyAilmentDuration" or name == "Duration" then
            v.IncAilmentDuration = v.IncAilmentDuration + f; return true
        end
        if name == "Life" then v.IncLife = v.IncLife + f; return true end
        if name == "Ward" then v.IncWard = v.IncWard + f; return true end
        return false
    end

    if mtype == "MORE" then
        local lm = safeLogMore(val)
        if name == "Damage" then
            if isPoisonKw then
                v.LogMorePoison = v.LogMorePoison + lm
            elseif isIgniteKw then
                v.LogMoreIgnite = v.LogMoreIgnite + lm
            elseif isBleedKw then
                v.LogMoreBleed = v.LogMoreBleed + lm
            elseif isDotOnly then
                v.LogMoreAilmentGeneric = v.LogMoreAilmentGeneric + lm
            elseif isHitOnly then
                v.LogMoreHitGeneric = v.LogMoreHitGeneric + lm
            else
                v.LogMoreHitGeneric = v.LogMoreHitGeneric + lm
                v.LogMoreAilmentGeneric = v.LogMoreAilmentGeneric + lm
            end
            return true
        end
        if name == "PhysicalDamage" then
            v.LogMoreHitPhys = v.LogMoreHitPhys + lm
            if not isHitOnly then v.LogMoreBleed = v.LogMoreBleed + lm end
            return true
        end
        if name == "FireDamage" then
            v.LogMoreHitFire = v.LogMoreHitFire + lm
            if not isHitOnly then v.LogMoreIgnite = v.LogMoreIgnite + lm end
            return true
        end
        if name == "ColdDamage" then v.LogMoreHitCold = v.LogMoreHitCold + lm; return true end
        if name == "LightningDamage" then v.LogMoreHitLight = v.LogMoreHitLight + lm; return true end
        if name == "ChaosDamage" then
            v.LogMoreHitChaos = v.LogMoreHitChaos + lm
            if not isHitOnly then v.LogMorePoison = v.LogMorePoison + lm end
            return true
        end
        if name == "ElementalDamage" then
            v.LogMoreHitEle = v.LogMoreHitEle + lm
            if not isHitOnly then v.LogMoreIgnite = v.LogMoreIgnite + lm end
            return true
        end
        if name == "Speed" or name == "BrandActivationFrequency" then v.LogMoreSpeed = v.LogMoreSpeed + lm; return true end
        if name == "CritChance" then v.LogMoreCrit = v.LogMoreCrit + lm; return true end
        -- Multistrike / Awakened Multistrike per-repeat MORE damage averaged over repeat cycle
        if name == "RepeatOneDamage" or name == "RepeatTwoDamage" then
            v.LogMoreHitGeneric = v.LogMoreHitGeneric + safeLogMore(val * 0.33)
            return true
        end
        if name == "RepeatThreeDamage" then
            v.LogMoreHitGeneric = v.LogMoreHitGeneric + safeLogMore(val * 0.25)
            return true
        end
        if name == "AreaOfEffect" then v.IncAreaOfEffect = v.IncAreaOfEffect + val / 100.0; return true end
        if name == "Duration" then v.IncAilmentDuration = v.IncAilmentDuration + val / 100.0; return true end
        if name == "CurseEffect" then
            local clm = safeLogMore(val * 0.16)
            v.LogMoreHitGeneric = v.LogMoreHitGeneric + clm
            v.LogMoreAilmentGeneric = v.LogMoreAilmentGeneric + clm
            return true
        end
    end

    return false
end

-- Reverse lookup from PoB grantedEffectId -> display support gem name (for ExtraSupport pseudo-links & triggers)
local SUPPORT_NAME_BY_EFFECT_ID = {}
for _, gem in pairs(data.gems) do
    local ge = gem.grantedEffect
    if ge and ge.support and gem.name and gem.grantedEffectId then
        if not SUPPORT_NAME_BY_EFFECT_ID[gem.grantedEffectId] then
            SUPPORT_NAME_BY_EFFECT_ID[gem.grantedEffectId] = gem.name
        end
    end
end

-- Stat names whose archetype/condition scope is implicit in PoB's CalcOffence
-- (so PoB's ModParser omits the redundant flag/condition on the mod itself).
-- Injecting these gates AFTER condition parsing ensures they never leak onto unrelated skills!
local IMPLICIT_KW_BY_STAT = {
    ["BrandActivationFrequency"] = KeywordFlag.Brand or 0,
    ["TotemPlacementSpeed"] = KeywordFlag.Totem or 0,
    ["TrapThrowingSpeed"] = KeywordFlag.Trap or 0,
    ["TrapThrowCount"] = KeywordFlag.Trap or 0,
    ["MineLayingSpeed"] = KeywordFlag.Mine or 0,
    ["MineThrowCount"] = KeywordFlag.Mine or 0,
}
local IMPLICIT_MODFLAG_BY_STAT = {
    ["Condition:CanGainRage"] = ModFlag.Attack or 0,
    ["Condition:ArcaneSurge"] = ModFlag.Spell or 0,
    ["SealCount"] = ModFlag.Spell or 0,
    ["AdditionalStrikeTarget"] = ModFlag.Melee or 0,
    ["ForkCountMax"] = ModFlag.Projectile or 0,
    ["FarShot"] = ModFlag.Projectile or 0,
    ["ProjectilesReturn"] = ModFlag.Projectile or 0,
    ["ReturningProjectiles"] = ModFlag.Projectile or 0,
    ["ProjectileReturn"] = ModFlag.Projectile or 0,
    ["RepeatOneDamage"] = ModFlag.Attack or 0,
    ["RepeatTwoDamage"] = ModFlag.Attack or 0,
    ["RepeatThreeDamage"] = ModFlag.Attack or 0,
}
local IMPLICIT_COND_BY_STAT = {
    ["PowerChargesMax"] = 256,
    ["FrenzyChargesMax"] = 512,
    ["EnduranceChargesMax"] = 1024,
    ["Condition:DoubledInherentDualWieldingSpeed"] = 8192,
}

-- Compiles a PoB ModList into a tag-preserving TaggedItemFeature (BaseVec + TaggedDeltas + ExtraSupports).
-- Preserves EVERY PoB ModFlag, KeywordFlag, ModFlagOr, KeywordFlagAnd, SkillType, SocketedInSlot
-- (Body Armour / Weapon 1 / Helmet / Gloves / Boots), ExtraSupport (pseudo-links + triggers), and GemProperty tag!
local function compileModListTagged(srcMods, itemSlotName, allowGlobalEffect, isAscendancy)
    local baseVec = newEmptyVec()
    local deltas = {}
    local extraSupports = {}
    if not srcMods then
        baseVec._noEleBits = nil
        return baseVec, deltas, extraSupports
    end

    local function processSingleMod(mod, outerCondMask, outerBilinAxis, outerBilinDiv, outerBilinMax, isEnemyMod)
        if not mod or not mod.name then return end

        -- Unwrap PoB EnemyModifier & ExtraAura LIST wrappers (Yoke, Exposure, Deadeye Tailwind, Necro Commander of Darkness, Guardian/Champion auras!)
        if mod.type == "LIST" and (mod.name == "EnemyModifier" or mod.name == "ExtraAura") and type(mod.value) == "table" and mod.value.mod then
            local inner = mod.value.mod
            local isEn = (mod.name == "EnemyModifier")
            local cMask = outerCondMask or 0
            local bAxis, bDiv, bMax = outerBilinAxis, outerBilinDiv or 1, outerBilinMax or 0
            for i = 1, #mod do
                local cond = mod[i]
                if type(cond) == "table" and cond.type then
                    local ct = cond.type
                    if (ct == "Condition" or ct == "ActorCondition" or ct == "EnemyCondition") and not cond.neg then
                        if not isAscendancy then
                            local vname = cond.var
                            if vname and COND_VAR_MAP[vname] then
                                cMask = bor(cMask, COND_VAR_MAP[vname])
                            elseif vname and not ALWAYS_ACTIVE_COND_VARS[vname] then
                                return
                            end
                        end
                    elseif ct == "Multiplier" and cond.var and BILINEAR_MULT_MAP[cond.var] then
                        bAxis = BILINEAR_MULT_MAP[cond.var]
                        bDiv = tonumber(cond.div) or 1
                        if tonumber(cond.limit) and tonumber(inner.value) and inner.value ~= 0 then
                            bMax = math.abs(tonumber(cond.limit) / tonumber(inner.value))
                        end
                    end
                end
            end
            processSingleMod(inner, cMask, bAxis, bDiv, bMax, isEn)
            return
        end

        -- Handle PoB Mark-Effect modifiers: mod("CurseEffect", "INC", val, { type = "SkillType", skillType = SkillType.Mark })
        -- Boosts DPS of any marked-enemy skill (e.g. Deadeye Focal Point, Marked for Death, Mark the Prey) when IsCursed (128)!
        if mod.name == "CurseEffect" and mod.type == "INC" and type(mod.value) == "number" and mod.value > 0 and SkillType and SkillType.Mark then
            local hasMarkSkillType = false
            for i = 1, #mod do
                local c = mod[i]
                if type(c) == "table" and c.type == "SkillType" and not c.neg and c.skillType == SkillType.Mark then
                    hasMarkSkillType = true
                    break
                end
            end
            if hasMarkSkillType then
                local dv = newEmptyVec()
                dv.LogMoreHitGeneric = safeLogMore(mod.value * 0.28)
                dv._noEleBits = nil
                table.insert(deltas, {
                    ModFlags = 0,
                    KeywordFlags = 0,
                    ModFlagOr = 0,
                    KeywordFlagAnd = 0,
                    RequiredConditions = bor(outerCondMask or 0, 128),
                    ExcludedConditions = 0,
                    Delta = dv
                })
                return
            end
        end

        local rawFlags = type(mod.flags) == "number" and mod.flags or 0
        local rawKw = type(mod.keywordFlags) == "number" and mod.keywordFlags or 0

        -- Skip Unarmed / Fishing mods
        if band(rawFlags, bor(ModFlag.Unarmed or 0, ModFlag.Fishing or 0)) ~= 0 then
            return
        end

        -- Parse mod condition & bilinear scaling tags systematically (Law 1!)
        local modFlagOr = 0
        local kwFlagAnd = 0
        local reqSkillTypes = nil
        local exclSkillTypes = nil
        local reqGemTags = nil
        local socketedInSlot = nil
        local condMask = outerCondMask or 0
        local exclCondMask = 0
        local bilinAxis = outerBilinAxis
        local bilinDiv = outerBilinDiv or 1
        local bilinMax = outerBilinMax or 0
        local fixedScale = 1.0
        local modIsEnemy = isEnemyMod == true

        for i = 1, #mod do
            local cond = mod[i]
            if type(cond) == "table" and cond.type then
                local ct = cond.type
                if ct == "SkillType" and type(cond.skillType) == "number" then
                    if cond.neg then
                        exclSkillTypes = exclSkillTypes or {}
                        table.insert(exclSkillTypes, cond.skillType)
                    else
                        reqSkillTypes = reqSkillTypes or {}
                        table.insert(reqSkillTypes, cond.skillType)
                    end
                elseif ct == "ModFlagOr" and type(cond.modFlags) == "number" then
                    modFlagOr = bor(modFlagOr, cond.modFlags)
                elseif ct == "KeywordFlagAnd" and type(cond.keywordFlags) == "number" then
                    kwFlagAnd = bor(kwFlagAnd, cond.keywordFlags)
                elseif ct == "SocketedIn" then
                    local targetSlot = cond.slotName or itemSlotName
                    if not targetSlot or targetSlot == "" or targetSlot == "{SlotName}" then
                        targetSlot = itemSlotName
                    end
                    if (targetSlot ~= "Body Armour" and targetSlot ~= "Weapon 1" and targetSlot ~= "Helmet" and targetSlot ~= "Gloves" and targetSlot ~= "Boots") or cond.socketColor then
                        return
                    end
                    socketedInSlot = targetSlot
                    if type(cond.keyword) == "string" and cond.keyword ~= "" then
                        reqGemTags = reqGemTags or {}
                        table.insert(reqGemTags, cond.keyword:lower())
                    end
                elseif ct == "GlobalEffect" and (allowGlobalEffect or isAscendancy) then
                    if cond.effectType == "Curse" or cond.effectType == "Debuff" or cond.effectType == "AuraDebuff" then
                        modIsEnemy = true
                    end
                elseif ct == "Condition" or ct == "ActorCondition" or ct == "EnemyCondition" then
                    if isAscendancy then
                        -- Ascendancy combat conditions stay active during screening, EXCEPT specific equipped-flask
                        -- prerequisites (e.g. HaveBismuthFlask / HaveAmethystFlask / HaveDiamondFlask) which are NOT
                        -- guaranteed equipped unless explicitly budgeted!
                        local vname = cond.var
                        if type(vname) == "string" and vname:find("^Have.*Flask$") then
                            return
                        end
                    elseif cond.neg then
                        local vname = cond.var
                        if vname == "KilledRecently" or vname == "HaveNotKilledRecently" then
                            -- On single-target Pinnacle Bosses, "haven't Killed Recently" is active!
                        elseif vname and COND_VAR_MAP[vname] then
                            exclCondMask = bor(exclCondMask, COND_VAR_MAP[vname])
                        else
                            return
                        end
                    else
                        local vname = cond.var
                        if vname and ALWAYS_ACTIVE_COND_VARS[vname] then
                            -- Local weapon "{Hand}Attack" (Paradoxica/Voidforge/Rakiata/Ephemeral Edge!) or PinnacleBoss -> active!
                        elseif vname and COND_VAR_MAP[vname] then
                            condMask = bor(condMask, COND_VAR_MAP[vname])
                        elseif type(cond.varList) == "table" and #cond.varList > 0 then
                            local matchedBit = nil
                            for _, vl in ipairs(cond.varList) do
                                if COND_VAR_MAP[vl] then matchedBit = COND_VAR_MAP[vl]; break end
                            end
                            if matchedBit then condMask = bor(condMask, matchedBit) else return end
                        else
                            return
                        end
                    end
                elseif ct == "Global" then
                    -- PoB { type = "Global" } marker: always applies globally (recovers 273+ previously dropped real mods!)
                elseif ct == "SlotName" then
                    local sn = cond.slotName
                    if sn == "Weapon 2" then
                        condMask = bor(condMask, 16384) -- UsingShield
                    elseif sn == "Body Armour" or sn == "Helmet" or sn == "Gloves" or sn == "Boots" then
                        -- Always equipped slot
                    else
                        return
                    end
                elseif ct == "SkillName" then
                    if type(cond.skillName) == "string" and cond.skillName ~= "" then
                        reqGemTags = reqGemTags or {}
                        table.insert(reqGemTags, cond.skillName:lower())
                    else
                        return
                    end
                elseif ct == "StatThreshold" then
                    -- Standard attribute/stat thresholds (e.g. The Magnate Str >= 200, Drillneck, Martial Mastery)
                    local thr = tonumber(cond.threshold) or 0
                    if cond.upper or thr > 260 then
                        return
                    end
                elseif ct == "MultiplierThreshold" then
                    local mv = cond.var
                    if not cond.upper and mv then
                        if mv == "PowerCharge" or mv == "PowerChargeMax" then condMask = bor(condMask, 256)
                        elseif mv == "FrenzyCharge" or mv == "FrenzyChargeMax" then condMask = bor(condMask, 512)
                        elseif mv == "EnduranceCharge" or mv == "EnduranceChargeMax" then condMask = bor(condMask, 1024)
                        elseif mv == "ResonanceCount" then condMask = bor(condMask, 4096) -- Trinity elemental penetration!
                        elseif mv == "Rage" then condMask = bor(condMask, 8) -- Rage support speed!
                        elseif mv == "ChannellingTime" then condMask = bor(condMask, 4194304)
                        else return end
                    else
                        return
                    end
                elseif ct == "PerStat" then
                    local stName = cond.stat
                    local mapped = stName and BILINEAR_STAT_MAP[stName] or nil
                    if not mapped and type(cond.statList) == "table" and #cond.statList == 3 then
                        local hasStr, hasDex, hasInt = false, false, false
                        for _, sls in ipairs(cond.statList) do
                            if sls == "Str" then hasStr = true
                            elseif sls == "Dex" then hasDex = true
                            elseif sls == "Int" then hasInt = true end
                        end
                        if hasStr and hasDex and hasInt then
                            mapped = "AllAttr"
                        end
                    end
                    if not mapped or bilinAxis ~= nil then return end
                    bilinAxis = mapped
                    bilinDiv = tonumber(cond.div) or 1
                    if tonumber(cond.limit) and type(mod.value) == "number" and mod.value ~= 0 then
                        bilinMax = math.abs(tonumber(cond.limit) / mod.value)
                    end
                elseif ct == "PercentStat" then
                    local stName = cond.stat
                    local mapped = stName and BILINEAR_STAT_MAP[stName] or nil
                    local pct = tonumber(cond.percent) or 0
                    if not mapped or pct <= 0 or bilinAxis ~= nil then return end
                    bilinAxis = mapped
                    bilinDiv = 100.0 / pct
                    if tonumber(cond.limit) and type(mod.value) == "number" and mod.value ~= 0 then
                        bilinMax = math.abs(tonumber(cond.limit) / mod.value)
                    end
                elseif ct == "Multiplier" then
                    local mv = cond.var
                    -- Handle SocketedGemsIn{SlotName} (e.g. Pragmatism: -2 to level per socketed gem on a 6L = -12!)
                    if type(mv) == "string" and mv:find("^SocketedGemsIn") then
                        local tSlot = socketedInSlot or itemSlotName or "Body Armour"
                        local estGems = (tSlot == "Body Armour") and 6 or ((tSlot == "Helmet" or tSlot == "Gloves" or tSlot == "Boots") and 4 or 3)
                        fixedScale = fixedScale * estGems
                    else
                        local mapped = mv and BILINEAR_MULT_MAP[mv] or nil
                        if not mapped or bilinAxis ~= nil then return end
                        bilinAxis = mapped
                        bilinDiv = tonumber(cond.div) or 1
                        if mapped == "Resonance" then condMask = bor(condMask, 4096) end
                        if mapped == "ElusiveEffect" then condMask = bor(condMask, 2048) end
                        if tonumber(cond.limit) and type(mod.value) == "number" and mod.value ~= 0 then
                            bilinMax = math.abs(tonumber(cond.limit) / mod.value)
                        end
                    end
                elseif ct == "DistanceRamp" then
                    -- Evaluate projectile distance scaling (e.g. Far Shot) at realistic mid-range (50% of max ramp)
                    fixedScale = fixedScale * 0.55
                else
                    -- Skip unmodeled / exotic conditions safely
                    return
                end
            end
        end

        -- Capture ExtraSupport LIST mods (pseudo-6L supports & built-in trigger supports)
        if mod.type == "LIST" and mod.name == "ExtraSupport" and type(mod.value) == "table" then
            local val = mod.value
            local sid = tostring(val.skillId or "")
            if sid ~= "" then
                local isTrig = sid:lower():find("trigger") ~= nil
                local supName = SUPPORT_NAME_BY_EFFECT_ID[sid] or sid
                table.insert(extraSupports, {
                    Name = supName,
                    SkillId = sid,
                    Level = tonumber(val.level) or 1,
                    Slot = socketedInSlot or itemSlotName or "Body Armour",
                    IsTrigger = isTrig
                })
            end
            return
        end

        -- Strip damage-mode bits already routed into separate hit/dot/ailment channels in ModFeatureVec
        local gateModFlags = band(rawFlags, bnot(MOD_MODE_STRIP_MASK))
        local gateKwFlags = band(rawKw, bnot(KW_AILMENT_STRIP_MASK))
        if band(gateKwFlags, bnot(KeywordFlag.MatchAll or 0)) == 0 then
            gateKwFlags = 0
        end
        if modFlagOr ~= 0 then
            modFlagOr = band(modFlagOr, bnot(MOD_MODE_STRIP_MASK))
        end

        -- Inject implicit PoB archetype/condition gates for stat names whose scope is implicit in PoB's CalcOffence
        local impKw = IMPLICIT_KW_BY_STAT[mod.name]
        if impKw and impKw ~= 0 then
            gateKwFlags = bor(gateKwFlags, impKw)
        end
        local impMf = IMPLICIT_MODFLAG_BY_STAT[mod.name]
        if impMf and impMf ~= 0 then
            gateModFlags = bor(gateModFlags, impMf)
        end
        local impCond = IMPLICIT_COND_BY_STAT[mod.name]
        if impCond and impCond ~= 0 then
            condMask = bor(condMask, impCond)
        end

        -- Drop mods that exclusively target non-playable archetypes
        if gateKwFlags ~= 0 and band(gateKwFlags, NON_PLAYABLE_KW_MASK) ~= 0 then
            local isMatchAll = band(gateKwFlags, KeywordFlag.MatchAll or 0) ~= 0
            local playableBits = band(gateKwFlags, bnot(bor(NON_PLAYABLE_KW_MASK, KeywordFlag.MatchAll or 0)))
            if isMatchAll or playableBits == 0 then
                return
            end
        end

        -- Handle GemProperty LIST mods (+levels / +quality)
        if mod.type == "LIST" and mod.name == "GemProperty" and type(mod.value) == "table" then
            local val = mod.value
            if (val.key == "level" or val.key == "quality") and type(val.value) == "number" and val.value ~= 0 then
                local gemTags = {}
                if reqGemTags then
                    for _, t in ipairs(reqGemTags) do table.insert(gemTags, t) end
                end
                if type(val.keywordList) == "table" then
                    for _, kwStr in ipairs(val.keywordList) do
                        if type(kwStr) == "string" and kwStr ~= "" then
                            table.insert(gemTags, kwStr:lower())
                        end
                    end
                elseif type(val.keyword) == "string" and val.keyword ~= "" then
                    table.insert(gemTags, val.keyword:lower())
                end

                local dv = newEmptyVec()
                local scaledVal = val.value * fixedScale
                if val.key == "level" then
                    dv.GemLevels = scaledVal
                else
                    dv.LogMoreHitGeneric = safeLogMore(scaledVal * 0.35)
                end
                dv._noEleBits = nil

                if #gemTags == 0 and not socketedInSlot and condMask == 0 and exclCondMask == 0 and not bilinAxis and gateModFlags == 0 and gateKwFlags == 0 and modFlagOr == 0 and kwFlagAnd == 0 and not reqSkillTypes and not exclSkillTypes then
                    if val.key == "level" then baseVec.GemLevels = baseVec.GemLevels + scaledVal
                    else baseVec.LogMoreHitGeneric = baseVec.LogMoreHitGeneric + dv.LogMoreHitGeneric end
                else
                    table.insert(deltas, {
                        ModFlags = toU32(gateModFlags),
                        KeywordFlags = toU32(gateKwFlags),
                        ModFlagOr = toU32(modFlagOr),
                        KeywordFlagAnd = toU32(kwFlagAnd),
                        RequiredSkillTypes = reqSkillTypes,
                        ExcludedSkillTypes = exclSkillTypes,
                        RequiredGemTags = #gemTags > 0 and gemTags or nil,
                        SocketedInSlot = socketedInSlot,
                        RequiredConditions = toU32(condMask),
                        ExcludedConditions = toU32(exclCondMask),
                        BilinearAxis = bilinAxis,
                        BilinearDiv = bilinDiv,
                        BilinearMaxStacks = bilinMax,
                        Delta = dv
                    })
                end
            end
        else
            local isGated = (gateModFlags ~= 0) or (gateKwFlags ~= 0) or (modFlagOr ~= 0) or (kwFlagAnd ~= 0)
                or (reqSkillTypes ~= nil) or (exclSkillTypes ~= nil) or (reqGemTags ~= nil) or (socketedInSlot ~= nil)
                or (condMask ~= 0) or (exclCondMask ~= 0) or (bilinAxis ~= nil)
            if not isGated then
                applyModPayload(baseVec, mod, rawFlags, rawKw, modIsEnemy)
            else
                local dv = newEmptyVec()
                if applyModPayload(dv, mod, rawFlags, rawKw, modIsEnemy) then
                    dv._noEleBits = nil
                    table.insert(deltas, {
                        ModFlags = toU32(gateModFlags),
                        KeywordFlags = toU32(gateKwFlags),
                        ModFlagOr = toU32(modFlagOr),
                        KeywordFlagAnd = toU32(kwFlagAnd),
                        RequiredSkillTypes = reqSkillTypes,
                        ExcludedSkillTypes = exclSkillTypes,
                        RequiredGemTags = reqGemTags,
                        SocketedInSlot = socketedInSlot,
                        RequiredConditions = toU32(condMask),
                        ExcludedConditions = toU32(exclCondMask),
                        BilinearAxis = bilinAxis,
                        BilinearDiv = bilinDiv,
                        BilinearMaxStacks = bilinMax,
                        Delta = dv
                    })
                end
            end
        end
    end

    for _, mod in ipairs(srcMods) do
        processSingleMod(mod, 0, nil, 1, 0, false)
    end

    baseVec._noEleBits = nil
    return baseVec, deltas, extraSupports
end

local function handleExportModFeatures()
    local calcs = build.calcsTab.calcs
    local supportEntries = {}
    local uniqueEntries = {}

    -- 1. Compile every valid support gem with full PoB tag preservation
    local seenSup = {}
    for _, gem in pairs(data.gems) do
        local ge = gem.grantedEffect
        if ge and gem.name and not seenSup[gem.name] and not isDisallowedSupportGem(gem, ge) then
            seenSup[gem.name] = true
            local ml = new("ModList"):ModList()
            local useLvl = math.min(20, gem.naturalMaxLevel or 20)
            local ok = pcall(function()
                calcs.mergeSkillInstanceMods(nil, ml, {
                    grantedEffect = ge,
                    level = useLvl,
                    quality = 20,
                    qualityId = "Default"
                })
            end)
            local baseVec, deltas = compileModListTagged(ok and ml or nil, nil)
            local nl = gem.name:lower()
            if nl:find("spell echo") then
                local dv = newEmptyVec(); dv.Flags = 128; dv._noEleBits = nil
                table.insert(deltas, { ModFlags = toU32(ModFlag.Spell), KeywordFlags = 0, ModFlagOr = 0, KeywordFlagAnd = 0, Delta = dv })
            elseif nl:find("multistrike") then
                local hasSpd = baseVec.LogMoreSpeed >= 0.1
                for _, dl in ipairs(deltas) do
                    if dl.Delta and dl.Delta.LogMoreSpeed >= 0.1 then hasSpd = true; break end
                end
                local dv = newEmptyVec()
                if not hasSpd then dv.LogMoreSpeed = safeLogMore(44) end
                dv.LogMoreHitGeneric = safeLogMore(18)
                dv.Flags = 256
                dv._noEleBits = nil
                table.insert(deltas, { ModFlags = toU32(ModFlag.Melee), KeywordFlags = 0, ModFlagOr = 0, KeywordFlagAnd = 0, Delta = dv })
            elseif nl == "shockwave" then
                local dv = newEmptyVec(); dv.LogMoreHitGeneric = safeLogMore(45); dv._noEleBits = nil
                table.insert(deltas, { ModFlags = toU32(ModFlag.Melee), KeywordFlags = 0, ModFlagOr = 0, KeywordFlagAnd = 0, Delta = dv })
            elseif nl == "void shockwave" then
                local dv = newEmptyVec(); dv.LogMoreHitGeneric = safeLogMore(55); dv._noEleBits = nil
                table.insert(deltas, { ModFlags = toU32(ModFlag.Melee), KeywordFlags = 0, ModFlagOr = 0, KeywordFlagAnd = 0, Delta = dv })
            elseif nl == "mirage archer" then
                -- Mirage Archer fires alongside the player (~35% real FullDPS contribution, verified exactly by PoB calcFullDPS!)
                local dv = newEmptyVec()
                dv.LogMoreHitGeneric = safeLogMore(35)
                dv.LogMoreAilmentGeneric = safeLogMore(35)
                dv._noEleBits = nil
                table.insert(deltas, { ModFlags = toU32(ModFlag.Bow), KeywordFlags = 0, ModFlagOr = 0, KeywordFlagAnd = 0, Delta = dv })
            elseif nl == "trinity" then
                -- Trinity Support: 30% more Ele Dmg + 16% Ele Pen at 50 Resonance (strictly gated on IsMultiEle = 4096!)
                local dv = newEmptyVec()
                dv.LogMoreHitEle = safeLogMore(30)
                dv.PenFire = 0.16; dv.PenCold = 0.16; dv.PenLight = 0.16
                dv._noEleBits = nil
                table.insert(deltas, { ModFlags = 0, KeywordFlags = 0, ModFlagOr = 0, KeywordFlagAnd = 0, RequiredConditions = 4096, Delta = dv })
            elseif nl == "nightblade" then
                -- Nightblade Support: Elusive crit multi (~+140% crit multi + 1.5% base crit on Claws/Daggers, gated on HasElusive = 2048!)
                local dv = newEmptyVec()
                dv.CritMulti = 1.40
                dv.FlatCrit = 0.015
                dv.Flags = 262144
                dv._noEleBits = nil
                table.insert(deltas, { ModFlags = 0, KeywordFlags = 0, ModFlagOr = 0, KeywordFlagAnd = 0, RequiredConditions = 2048, Delta = dv })
            end
            local supWeps = nil
            if ge.weaponTypes then
                supWeps = {}
                for wname, okW in pairs(ge.weaponTypes) do
                    if okW then table.insert(supWeps, wname) end
                end
            end
            supportEntries[gem.name] = {
                BaseVec = baseVec,
                TaggedDeltas = deltas,
                ExtraSupports = {},
                AllowedWeaponTypes = supWeps,
                MaxSockets = 0,
                WeaponModFlags = 0,
                IsWeapon = false,
                IsTwoHand = false,
                IsShield = false
            }
        end
    end

    -- 2. Compile every unique item with full PoB tag, slot, pseudo-link, trigger, and coupling preservation
    local seenUni = {}
    if data.uniques then
        for category, list in pairs(data.uniques) do
            if type(list) == "table" and category ~= "flask" and category ~= "jewel" and category ~= "tincture" and category ~= "graft" and category ~= "fishing" then
                for _, raw in ipairs(list) do
                    if type(raw) == "string" then
                        local item = getOrCreateItem("Rarity: UNIQUE\n" .. raw)
                        if item and item.title and item.base and not seenUni[item.title] then
                            seenUni[item.title] = true
                            local slotName, isTwoHandWep = mapBaseTypeToSlot(item.baseName, item.base)
                            local wd = item.weaponData and item.weaponData[1] or nil
                            -- Dual-slot items (Weapons & Rings) store mods in item.slotModList[1] while single-slot items use item.modList!
                            local srcMods = item.modList or (item.slotModList and item.slotModList[1])
                            local isWep = item.base.weapon and true or false
                            local isShield = item.base.type == "Shield"
                            local maxSockets = (slotName == "Body Armour" or (isWep and isTwoHandWep)) and 6
                                or ((slotName == "Helmet" or slotName == "Gloves" or slotName == "Boots") and 4)
                                or ((isWep or isShield) and 3) or 0
                            local isGlassCannon = false
                            local rawTriggerCooldown = 0
                            local rawTriggerCondition = ""
                            if item.explicitModLines then
                                for _, ml in ipairs(item.explicitModLines) do
                                    local l = ml.line and ml.line:lower() or ""
                                    if (l:find("increased physical damage taken") or l:find("increased elemental damage taken") or l:find("increased damage taken"))
                                        and not l:find("enemies") and not l:find("minions") then
                                        isGlassCannon = true
                                    end
                                    -- Exact physical linkable socket topology constraints (Crest of Desire=1, Kaom's=0, Abyssal sockets, etc.)
                                    if l:find("has no sockets") then
                                        maxSockets = 0
                                    elseif l:find("has 1 socket") or l:find("sockets cannot be linked") then
                                        maxSockets = math.min(maxSockets, 1)
                                    elseif l:find("has 2 sockets") then
                                        maxSockets = math.min(maxSockets, 2)
                                    elseif l:find("has 3 sockets") then
                                        maxSockets = math.min(maxSockets, 3)
                                    else
                                        local abCnt = l:match("has (%d+) abyssal socket")
                                        if abCnt then
                                            maxSockets = math.max(0, maxSockets - (tonumber(abCnt) or 0))
                                        end
                                    end
                                    if l:find("trigger a socketed spell") or l:find("trigger socketed spell") or l:find("trigger a socketed bow") then
                                        local cdMatch = l:match("([%d%.]+)%s*second cooldown")
                                        rawTriggerCooldown = tonumber(cdMatch) or 0.25
                                        if l:find("freeze") then rawTriggerCondition = "OnFreeze"
                                        elseif l:find("critical") or l:find("crit") then rawTriggerCondition = "OnCrit"
                                        elseif l:find("block") then rawTriggerCondition = "OnBlock"
                                        elseif l:find("bow") then rawTriggerCondition = "OnBowAttack"
                                        elseif l:find("attack") or l:find("hit") then rawTriggerCondition = "OnAttack"
                                        else rawTriggerCondition = "OnUse" end
                                    end
                                end
                            end

                            local baseVec, deltas, extraSupports = compileModListTagged(srcMods, slotName)
                            if rawTriggerCondition ~= "" then
                                local hasTrigEntry = false
                                for _, es in ipairs(extraSupports) do
                                    if es.IsTrigger then
                                        hasTrigEntry = true
                                        es.Cooldown = rawTriggerCooldown
                                        es.TriggerCondition = rawTriggerCondition
                                    end
                                end
                                if not hasTrigEntry then
                                    table.insert(extraSupports, {
                                        Name = "Item Trigger (" .. rawTriggerCondition .. ")",
                                        SkillId = "ItemTrigger_" .. rawTriggerCondition,
                                        Level = 1,
                                        Slot = slotName or "Weapon 1",
                                        IsTrigger = true,
                                        Cooldown = rawTriggerCooldown,
                                        TriggerCondition = rawTriggerCondition
                                    })
                                end
                            end

                            if isGlassCannon then
                                baseVec.Flags = bor(baseVec.Flags, 512)
                            end
                            if wd then
                                local wFire = ((wd.FireMin or 0) + (wd.FireMax or 0)) * 0.5
                                local wCold = ((wd.ColdMin or 0) + (wd.ColdMax or 0)) * 0.5
                                local wLight = ((wd.LightningMin or 0) + (wd.LightningMax or 0)) * 0.5
                                baseVec.WeaponPhysAvg = ((wd.PhysicalMin or 0) + (wd.PhysicalMax or 0)) * 0.5
                                baseVec.WeaponFireAvg = wFire
                                baseVec.WeaponColdAvg = wCold
                                baseVec.WeaponLightAvg = wLight
                                baseVec.WeaponEleAvg = wFire + wCold + wLight
                                baseVec.WeaponChaosAvg = ((wd.ChaosMin or 0) + (wd.ChaosMax or 0)) * 0.5
                                baseVec.WeaponAps = wd.AttackRate or 0
                                baseVec.WeaponCrit = (wd.CritChance or 0) / 100.0
                            end
                            if item.armourData and (tonumber(item.armourData.Ward) or 0) > 0 then
                                baseVec.FlatWard = baseVec.FlatWard + tonumber(item.armourData.Ward)
                            end

                            uniqueEntries[item.title] = {
                                BaseVec = baseVec,
                                TaggedDeltas = deltas,
                                ExtraSupports = extraSupports,
                                MaxSockets = maxSockets,
                                WeaponModFlags = toU32(computeWeaponModFlags(item)),
                                IsWeapon = isWep,
                                IsTwoHand = isTwoHandWep == true,
                                IsShield = isShield
                            }
                        end
                    end
                end
            end
        end
    end

    return {
        Success = true,
        Supports = supportEntries,
        Uniques = uniqueEntries
    }
end

-- Pre-index valid support gems ONCE at worker startup (~140 entries instead of scanning 1,100 data.gems per skill!)
local VALID_SUPPORT_GEMS = {}
do
    local seenSup = {}
    for _, gem in pairs(data.gems) do
        local ge = gem.grantedEffect
        if ge and gem.name and not seenSup[gem.name] and not isDisallowedSupportGem(gem, ge) then
            local low = gem.name:lower()
            if not low:find("^cast ") and not low:find("^trigger ") then
                seenSup[gem.name] = true
                table.insert(VALID_SUPPORT_GEMS, {
                    name = gem.name,
                    low = low,
                    ge = ge,
                    isAwak = (gem.name:find("^Awakened ") ~= nil) or (ge.plusVersionOf ~= nil),
                    isExcep = (gem.tags and gem.tags.exceptional == true) or false,
                    weaponTypes = ge.weaponTypes
                })
            end
        end
    end
end

-- Batched exact PoB evaluation: groups cases by (TreeHash, GearTier, GemLevel) inside LuaJIT so
-- applySolvedTree and applyBaselineConfig reuse the already-allocated 110-node passive tree across
-- identical-tree shells, while returning results in the EXACT original caller index order!
local function handleBatchEval(req)
    local cases = req.Cases or {}
    local n = #cases
    local results = {}
    if n == 0 then return { Success = true, Results = results } end

    local order = {}
    local sortKeys = {}
    local function buildEquipSig(c)
        local parts = {
            tostring(c.WeaponBaseCategory or ""),
            c.UseTwoHandBaseline and "2H" or "1H",
            tostring(c.OffhandMode or ""),
            tostring(c.GrantedByUniqueName or "")
        }
        if type(c.EquippedUniqueRawBySlot) == "table" then
            local sls = {}
            for k, _ in pairs(c.EquippedUniqueRawBySlot) do table.insert(sls, k) end
            table.sort(sls)
            for _, k in ipairs(sls) do
                local raw = tostring(c.EquippedUniqueRawBySlot[k] or "")
                table.insert(parts, k .. ":" .. tostring(#raw) .. ":" .. raw:sub(1, 48))
            end
        end
        return table.concat(parts, ";")
    end

    local function hasAuraAlteringSecondary(c)
        if type(c.SecondaryGroups) ~= "table" or #c.SecondaryGroups == 0 then return false end
        for _, sg in ipairs(c.SecondaryGroups) do
            if type(sg.SupportGemNames) == "table" then
                for _, sn in ipairs(sg.SupportGemNames) do
                    local low = tostring(sn):lower()
                    if low:find("blasphemy", 1, true) or low:find("generosity", 1, true) or low:find("arrogance", 1, true) then
                        return true
                    end
                end
            end
        end
        return false
    end

    for i = 1, n do
        local c = cases[i]
        local th = (c.SolvedTree and tostring(c.SolvedTree.TreeHash or "")) or ""
        local b = c.Baseline
        local gt = (b and tonumber(b.GearTier)) or 1
        local gl = (b and tonumber(b.GemLevel)) or 20
        local cl = (b and tonumber(b.CharacterLevel)) or 90
        order[i] = i
        sortKeys[i] = th .. "|" .. tostring(gt) .. "|" .. tostring(gl) .. "|" .. tostring(cl) .. "|" .. buildEquipSig(c)
    end
    if n > 2 then
        table.sort(order, function(a, b)
            local ka, kb = sortKeys[a], sortKeys[b]
            if ka ~= kb then return ka < kb end
            return a < b
        end)
    end

    local prevStateKey = nil
    local prevSpecEnv = nil
    local prevWasClean = false
    for i = 1, n do results[i] = { Success = false, Error = "Unprocessed" } end

    for _, origIdx in ipairs(order) do
        local c = cases[origIdx]
        local stateKey = sortKeys[origIdx]
        local curClean = not IMPORTED_MODE and not hasAuraAlteringSecondary(c)
        local useMainSlot = c.MainSkillSlot
        if c.GrantedByUniqueName and c.GrantedByUniqueName ~= "" then
            local uInfo = getUniqueCatalogInfo(c.GrantedByUniqueName)
            if uInfo then useMainSlot = uInfo.slot end
        end
        local reuseEnv = (prevSpecEnv ~= nil and prevWasClean and curClean and stateKey == prevStateKey)

        local okCase, errCase = pcall(function()
            if not reuseEnv then
                local hasTree = applySolvedTree(c.SolvedTree, false)
                applyBaselineConfig(c.Baseline, hasTree, c.SolvedTree, c.EquippedUniqueRawBySlot)
                local equipMap = c.EquippedUniqueRawBySlot or {}
                if c.GrantedByUniqueName and c.GrantedByUniqueName ~= "" then
                    local uInfo = getUniqueCatalogInfo(c.GrantedByUniqueName)
                    if uInfo then
                        if not equipMap[uInfo.slot] or equipMap[uInfo.slot] == "" then
                            local copyMap = {}
                            for k, v in pairs(equipMap) do copyMap[k] = v end
                            copyMap[uInfo.slot] = uInfo.raw
                            equipMap = copyMap
                        end
                        useMainSlot = uInfo.slot
                    end
                end
                local gearTier = (c.Baseline and c.Baseline.GearTier) or 1
                clearAndEquipItems(equipMap, c.WeaponBaseCategory, c.UseTwoHandBaseline, gearTier, c.SolvedTree, false, c.OffhandMode)
            end

            local gearTier = (c.Baseline and c.Baseline.GearTier) or 1
            local gemLvl = (c.Baseline and c.Baseline.GemLevel) or 20
            local gemQual = (c.Baseline and c.Baseline.GemQuality) or 20
            local auraNames = c.SolvedTree and c.SolvedTree.AuraGemNames or nil
            local auraEnlLvl = c.SolvedTree and c.SolvedTree.AuraEnlightenLevel or 0
            local ok, err, needsFull = setupSkillGroups(
                c.SkillGemName, c.SupportGemNames, gemLvl, gemQual,
                useMainSlot, c.SecondaryGroups, auraNames,
                c.MainSkillStageCount, c.MainSkillCount, c.MainActiveSkillIndex, auraEnlLvl, gearTier,
                c.GrantedSkillId, c.GrantedSkillLevel)
            if not ok then
                results[origIdx] = { Success = false, Error = err }
                prevStateKey = nil
                prevSpecEnv = nil
                prevWasClean = false
            else
                local fullFlag = needsFull or c.UseFullDps == true
                local out, env, cP, cE, cM = fastCalcOutput(nil, fullFlag, reuseEnv and prevSpecEnv or nil)
                if not reuseEnv then
                    local outBefore = out
                    out, env = autoTuneFlatAurasAndCwdt(out, env, fullFlag)
                    -- Only cache specEnv when autoTune did not mutate baseline gear/auras (100% bit-exactness!)
                    -- Per PoB Calcs.lua:93/411, keep env=nil when reusing cachedPlayerDB across distinct skill/FullDPS passes!
                    if curClean and out == outBefore and cP and cE then
                        prevStateKey = stateKey
                        prevSpecEnv = { cachedPlayerDB = cP, cachedEnemyDB = cE, cachedMinionDB = cM }
                        prevWasClean = true
                    else
                        prevStateKey = nil
                        prevSpecEnv = nil
                        prevWasClean = false
                    end
                end
                local m = extractMetrics(out, env)
                m.Success = true
                results[origIdx] = m
            end
        end)
        if not okCase then
            results[origIdx] = { Success = false, Error = tostring(errCase) }
            prevStateKey = nil
            prevSpecEnv = nil
            prevWasClean = false
        end
    end
    return { Success = true, Results = results }
end

-- Exports PoB's full passive tree graph (classes, ascendancies, connected nodes with ModList features)
-- and standard Aura/Herald gems ONCE at startup for C# matrix + Steiner-tree solving.
local function handleExportTreeData()
    local spec = build and build.spec
    local tree = spec and spec.tree
    if not tree or not tree.nodes or not tree.classes then
        return { Success = false, Error = "PassiveTree not initialized" }
    end

    local classesOut = {}
    for classId = 0, 6 do
        local cls = tree.classes[classId]
        if cls then
            local ascs = {}
            if cls.classes then
                for ascId, asc in pairs(cls.classes) do
                    if type(ascId) == "number" and ascId > 0 and asc and asc.name then
                        table.insert(ascs, {
                            AscendClassId = ascId,
                            Name = asc.name,
                            StartNodeId = tonumber(asc.startNodeId) or 0
                        })
                    end
                end
                table.sort(ascs, function(a, b) return a.AscendClassId < b.AscendClassId end)
            end
            table.insert(classesOut, {
                ClassId = classId,
                Name = cls.name or ("Class" .. tostring(classId)),
                StartNodeId = tonumber(cls.startNodeId) or 0,
                Ascendancies = ascs
            })
        end
    end

    local function extractNodeDefStats(ml)
        local d = {
            incLife = 0, flatLife = 0, incArm = 0, incEva = 0, incEs = 0, supp = 0,
            flatAcc = 0, incAcc = 0, resEff = 0, str = 0, dex = 0, intel = 0, manaSustain = 0,
            block = 0, spellBlock = 0, blockMax = 0,
            shieldBlock = 0, shieldSpellBlock = 0, dwBlock = 0, staffBlock = 0, staffSpellBlock = 0,
            maxFireRes = 0, maxColdRes = 0, maxLightRes = 0, maxChaosRes = 0,
            physTakenAsEle = 0, lifeRegenPct = 0, endurMax = 0, moveSpeed = 0
        }
        if not ml then return d end
        for _, mod in ipairs(ml) do
            if mod and mod.name and mod.type == "FLAG" and mod.value ~= false then
                if mod.name == "Condition:DoubledInherentDualWieldingBlock" then
                    d.dwBlock = d.dwBlock + 20
                elseif mod.name == "BlockChanceIsLucky" then
                    d.block = d.block + 10
                elseif mod.name == "SpellBlockChanceIsLucky" then
                    d.spellBlock = d.spellBlock + 10
                end
            elseif mod and mod.name and type(mod.value) == "number" and mod.value ~= 0 and #mod <= 1 then
                local isUncond, isShieldCond, isDwCond, isStaffCond = false, false, false, false
                local skipMod = false
                if #mod == 0 then
                    isUncond = true
                else
                    local c = mod[1]
                    if type(c) == "table" and c.type == "Global" then
                        isUncond = true
                    elseif type(c) == "table" and c.type == "SlotName" then
                        if c.slotName == "Weapon 2" then isShieldCond = true
                        elseif c.slotName == "Body Armour" then isUncond = true
                        else skipMod = true end
                    elseif type(c) == "table" and (c.type == "Condition" or c.type == "ActorCondition") and not c.neg then
                        if type(c.var) == "string" then
                            if c.var == "UsingShield" then isShieldCond = true
                            elseif c.var == "DualWielding" then isDwCond = true
                            elseif c.var == "UsingStaff" then isStaffCond = true
                            elseif c.var == "BlockedRecently" then isShieldCond = true; isDwCond = true; isStaffCond = true
                            else skipMod = true end
                        elseif type(c.varList) == "table" and #c.varList > 0 then
                            local matchedAny = false
                            for _, vl in ipairs(c.varList) do
                                if vl == "UsingShield" then isShieldCond = true; matchedAny = true
                                elseif vl == "DualWielding" then isDwCond = true; matchedAny = true
                                elseif vl == "UsingStaff" then isStaffCond = true; matchedAny = true end
                            end
                            if not matchedAny then skipMod = true end
                        else
                            skipMod = true
                        end
                    else
                        skipMod = true
                    end
                end
                if not skipMod then
                    local n, t, v = mod.name, mod.type, mod.value

                    if t == "INC" then
                        if n == "Life" and isUncond then d.incLife = d.incLife + v / 100.0
                        elseif (n == "Armour" or n == "ArmourAndEvasion" or n == "Defences") and isUncond then d.incArm = d.incArm + v / 100.0
                        elseif n == "Evasion" and isUncond then d.incEva = d.incEva + v / 100.0
                        elseif n == "EnergyShield" and isUncond then d.incEs = d.incEs + v / 100.0
                        elseif n == "Accuracy" and isUncond then d.incAcc = d.incAcc + v / 100.0
                        elseif (n == "ManaReservationEfficiency" or n == "ReservationEfficiency") and isUncond then d.resEff = d.resEff + v
                        elseif (n == "ManaRegen" or n == "Mana") and isUncond then d.manaSustain = d.manaSustain + v * 0.5
                        elseif n == "ManaCost" and v < 0 and isUncond then d.manaSustain = d.manaSustain - v * 2.0
                        elseif n == "MovementSpeed" and (isUncond or isShieldCond or isDwCond) then d.moveSpeed = d.moveSpeed + v
                        end
                    elseif t == "BASE" then
                        if n == "Life" and isUncond then d.flatLife = d.flatLife + v
                        elseif n == "SpellSuppressionChance" and isUncond then d.supp = d.supp + v
                        elseif n == "Accuracy" and isUncond then d.flatAcc = d.flatAcc + v
                        elseif (n == "ManaLeech" or n == "AttackDamageLeechedAsMana") and isUncond then d.manaSustain = d.manaSustain + v * 60.0
                        elseif n == "Str" and isUncond then d.str = d.str + v
                        elseif n == "Dex" and isUncond then d.dex = d.dex + v
                        elseif n == "Int" and isUncond then d.intel = d.intel + v
                        elseif n == "StrDex" and isUncond then d.str = d.str + v; d.dex = d.dex + v
                        elseif n == "StrInt" and isUncond then d.str = d.str + v; d.intel = d.intel + v
                        elseif n == "DexInt" and isUncond then d.dex = d.dex + v; d.intel = d.intel + v
                        elseif n == "AllAttributes" and isUncond then d.str = d.str + v; d.dex = d.dex + v; d.intel = d.intel + v
                        elseif n == "BlockChance" then
                            if isUncond then d.block = d.block + v end
                            if isShieldCond then d.shieldBlock = d.shieldBlock + v end
                            if isDwCond then d.dwBlock = d.dwBlock + v end
                            if isStaffCond then d.staffBlock = d.staffBlock + v end
                        elseif n == "SpellBlockChance" then
                            if isUncond then d.spellBlock = d.spellBlock + v end
                            if isShieldCond then d.shieldSpellBlock = d.shieldSpellBlock + v end
                            if isStaffCond then d.staffSpellBlock = d.staffSpellBlock + v end
                        elseif n == "BlockChanceMax" and (isUncond or isShieldCond or isDwCond or isStaffCond) then
                            d.blockMax = d.blockMax + v
                        elseif n == "FireResistMax" and isUncond then d.maxFireRes = d.maxFireRes + v
                        elseif n == "ColdResistMax" and isUncond then d.maxColdRes = d.maxColdRes + v
                        elseif n == "LightningResistMax" and isUncond then d.maxLightRes = d.maxLightRes + v
                        elseif n == "ElementalResistMax" and isUncond then
                            d.maxFireRes = d.maxFireRes + v; d.maxColdRes = d.maxColdRes + v; d.maxLightRes = d.maxLightRes + v
                        elseif n == "ChaosResistMax" and isUncond then d.maxChaosRes = d.maxChaosRes + v
                        elseif (n == "PhysicalDamageTakenAsFire" or n == "PhysicalDamageTakenAsCold" or n == "PhysicalDamageTakenAsLightning"
                            or n == "PhysicalDamageFromHitsTakenAsFire" or n == "PhysicalDamageFromHitsTakenAsCold" or n == "PhysicalDamageFromHitsTakenAsLightning") and isUncond then
                            d.physTakenAsEle = d.physTakenAsEle + v
                        elseif (n == "LifeRegenPercent" or n == "EnergyShieldRegenPercent") and isUncond then
                            d.lifeRegenPct = d.lifeRegenPct + v
                        elseif n == "EnduranceChargesMax" and isUncond then
                            d.endurMax = d.endurMax + v
                        end
                    end
                end
            end
        end
        return d
    end

    local function attachDefFields(target, ds)
        if ds.incLife ~= 0 then target.IncLife = ds.incLife end
        if ds.flatLife ~= 0 then target.FlatLife = ds.flatLife end
        if ds.incArm ~= 0 then target.IncArmour = ds.incArm end
        if ds.incEva ~= 0 then target.IncEvasion = ds.incEva end
        if ds.incEs ~= 0 then target.IncEs = ds.incEs end
        if ds.supp ~= 0 then target.SpellSuppress = ds.supp end
        if ds.flatAcc ~= 0 then target.FlatAcc = ds.flatAcc end
        if ds.incAcc ~= 0 then target.IncAcc = ds.incAcc end
        if ds.resEff ~= 0 then target.ManaResEff = ds.resEff end
        if ds.str ~= 0 then target.Str = ds.str end
        if ds.dex ~= 0 then target.Dex = ds.dex end
        if ds.intel ~= 0 then target.Int = ds.intel end
        if ds.manaSustain ~= 0 then target.ManaSustain = ds.manaSustain end
        if ds.block ~= 0 then target.BlockChance = ds.block end
        if ds.spellBlock ~= 0 then target.SpellBlockChance = ds.spellBlock end
        if ds.blockMax ~= 0 then target.BlockChanceMax = ds.blockMax end
        if ds.shieldBlock ~= 0 then target.ShieldBlockChance = ds.shieldBlock end
        if ds.shieldSpellBlock ~= 0 then target.ShieldSpellBlockChance = ds.shieldSpellBlock end
        if ds.dwBlock ~= 0 then target.DualWieldBlockChance = ds.dwBlock end
        if ds.staffBlock ~= 0 then target.StaffBlockChance = ds.staffBlock end
        if ds.staffSpellBlock ~= 0 then target.StaffSpellBlockChance = ds.staffSpellBlock end
        if ds.maxFireRes ~= 0 then target.MaxFireRes = ds.maxFireRes end
        if ds.maxColdRes ~= 0 then target.MaxColdRes = ds.maxColdRes end
        if ds.maxLightRes ~= 0 then target.MaxLightRes = ds.maxLightRes end
        if ds.maxChaosRes ~= 0 then target.MaxChaosRes = ds.maxChaosRes end
        if ds.physTakenAsEle ~= 0 then target.PhysTakenAsEle = ds.physTakenAsEle end
        if ds.lifeRegenPct ~= 0 then target.LifeRegenPct = ds.lifeRegenPct end
        if ds.endurMax ~= 0 then target.EnduranceMax = ds.endurMax end
        if ds.moveSpeed ~= 0 then target.MoveSpeed = ds.moveSpeed end
    end

    local function hasNonZeroVec(v)
        for _, val in pairs(v) do
            if type(val) == "number" and val ~= 0 then return true end
        end
        return false
    end

    local nodesOut = {}
    local masteriesOut = {}
    for id, node in pairs(tree.nodes) do
        if type(id) == "number" and node
            and not node.isProxy and not node.isBlighted and not node.isOnlyImage then
            -- Export ALL Passive Tree Masteries with their pre-compiled MasteryEffects!
            if node.type == "Mastery" and node.masteryEffects and #node.masteryEffects > 0 then
                local fxOut = {}
                for _, fx in ipairs(node.masteryEffects) do
                    local eid = fx.effect
                    local parsed = eid and tree.masteryEffects and tree.masteryEffects[eid]
                    if parsed and parsed.sd then
                        local desc = table.concat(parsed.sd, " | ")
                        local low = desc:lower()
                        local bv, dl = compileModListTagged(parsed.modList, nil, false, false)
                        local ds = extractNodeDefStats(parsed.modList)
                        local tag = ""
                        if low:find("resistance values as inverted") then tag = "InvertEleRes"
                        elseif low:find("suppress spell damage is lucky") then tag = "LuckySuppress"
                        elseif low:find("15%% chance to suppress spell damage if") then tag = "SuppressOnEvaGear"
                        elseif low:find("100%% increased energy shield from equipped helmet") then tag = "EsFromHelm"
                        elseif low:find("15%% increased maximum life if there are no life modifiers") then tag = "LifeNoBodyMod"
                        elseif low:find("10%% of leech is instant") then tag = "InstantLeech"
                        elseif low:find("strike skills target 1 additional") then tag = "ExtraStrike"
                        elseif low:find("12%% increased mana reservation efficiency") then tag = "ResEff12"; ds.resEff = math.max(ds.resEff, 12)
                        elseif low:find("2%% of energy shield regenerated per second") then tag = "EsRegen2"
                        elseif low:find("maximum power charges") then tag = "PowerCharge"
                        elseif low:find("maximum frenzy charges") then tag = "FrenzyCharge"
                        end
                        local fxEntry = {
                            EffectId = eid,
                            Description = desc,
                            SpecialTag = tag,
                        }
                        if hasNonZeroVec(bv) then fxEntry.BaseVec = bv end
                        if #dl > 0 then fxEntry.Deltas = dl end
                        attachDefFields(fxEntry, ds)
                        table.insert(fxOut, fxEntry)
                    end
                end
                if #fxOut > 0 then
                    table.insert(masteriesOut, {
                        Id = id,
                        Name = node.dn or "",
                        GroupId = tonumber(node.g) or 0,
                        Effects = fxOut
                    })
                end
            elseif node.type ~= "Mastery" and node.linkedId and #node.linkedId > 0 then
                local neighbors = {}
                for _, nid in ipairs(node.linkedId) do
                    local target = tree.nodes[nid]
                    if target and not target.isProxy and not target.isBlighted and target.type ~= "Mastery" then
                        table.insert(neighbors, nid)
                    end
                end
                if #neighbors > 0 then
                    local isAsc = (node.ascendancyName ~= nil and node.ascendancyName ~= "")
                    local bv, dl = compileModListTagged(node.modList, nil, isAsc, isAsc)
                    local ds = extractNodeDefStats(node.modList)
                    local nodeType = (node.isMultipleChoiceOption == true) and "Notable" or (node.type or "Normal")
                    local grantedTrig = ""
                    if isAsc then
                        if node.grantedSkills and #node.grantedSkills > 0 then
                            for _, gs in ipairs(node.grantedSkills) do
                                local ge = gs.skillId and data.skills and data.skills[gs.skillId]
                                local st = ge and ge.skillTypes
                                if st and (st[SkillType.InbuiltTrigger] or st[SkillType.Triggered] or gs.triggered) and (st[SkillType.Damage] or st[SkillType.Attack] or st[SkillType.DamageOverTime]) then
                                    grantedTrig = tostring(gs.skillId)
                                    break
                                end
                            end
                        elseif node.modList then
                            for _, m in ipairs(node.modList) do
                                if type(m) == "table" and m.name == "ExtraSkill" and type(m.value) == "table" and m.value.skillId then
                                    local ge = data.skills and data.skills[m.value.skillId]
                                    local st = ge and ge.skillTypes
                                    if st and (st[SkillType.InbuiltTrigger] or st[SkillType.Triggered]) and (st[SkillType.Damage] or st[SkillType.Attack] or st[SkillType.DamageOverTime]) then
                                        grantedTrig = tostring(m.value.skillId)
                                        break
                                    end
                                end
                            end
                        end
                    end
                    local entry = {
                        Id = id,
                        Name = node.dn or "",
                        Type = nodeType,
                        AscendancyName = node.ascendancyName or "",
                        GroupId = tonumber(node.g) or 0,
                        Neighbors = neighbors,
                        IsMultipleChoice = node.isMultipleChoice == true,
                        IsMultipleChoiceOption = node.isMultipleChoiceOption == true,
                        GrantedTriggerSkillId = grantedTrig ~= "" and grantedTrig or nil,
                    }
                    if node.type == "Keystone" or node.type == "Socket" then
                        if type(node.x) == "number" and type(node.y) == "number" then
                            entry.X = node.x
                            entry.Y = node.y
                        end
                        if node.type == "Socket" and node.nodesInRadius and node.nodesInRadius[3] then
                            local ksList = {}
                            for rId, rNode in pairs(node.nodesInRadius[3]) do
                                if rNode and rNode.type == "Keystone" and type(rId) == "number" then
                                    table.insert(ksList, rId)
                                end
                            end
                            if #ksList > 0 then entry.KeystonesInRadius = ksList end
                        end
                    end
                    if hasNonZeroVec(bv) then entry.BaseVec = bv end
                    if #dl > 0 then entry.Deltas = dl end
                    attachDefFields(entry, ds)
                    table.insert(nodesOut, entry)
                end
            end
        end
    end

    -- Export standard playable Auras, Defensive Layers & Heralds with exact Lv20 PoB ModLists & reservation % / flat
    local STANDARD_AURAS = {
        { Name = "Determination", Def = true, ResPct = 50 },
        { Name = "Grace", Def = true, ResPct = 50 },
        { Name = "Discipline", Def = true, ResPct = 35 },
        { Name = "Purity of Elements", Def = true, ResPct = 50 },
        { Name = "Purity of Fire", Def = true, ResPct = 35 },
        { Name = "Purity of Ice", Def = true, ResPct = 35 },
        { Name = "Purity of Lightning", Def = true, ResPct = 35 },
        { Name = "Flesh and Stone", Def = true, ResPct = 25 },
        { Name = "Tempest Shield", Def = true, ResPct = 25 },
        { Name = "Arctic Armour", Def = true, ResPct = 25 },
        { Name = "Petrified Blood", Def = true, ResPct = 35 },
        { Name = "Vitality", Def = true, ResPct = 8 },
        { Name = "Hatred", Def = false, ResPct = 50 },
        { Name = "Wrath", Def = false, ResPct = 50 },
        { Name = "Anger", Def = false, ResPct = 50 },
        { Name = "Zealotry", Def = false, ResPct = 50 },
        { Name = "Malevolence", Def = false, ResPct = 50 },
        { Name = "Pride", Def = false, ResPct = 50 },
        { Name = "Haste", Def = false, ResPct = 50 },
        { Name = "Summon Skitterbots", Def = false, ResPct = 35 },
        { Name = "Blood and Sand", Def = false, ResPct = 10 },
        { Name = "Precision", Def = false, ResPct = 12 },
        { Name = "Herald of Ice", Def = false, ResPct = 25 },
        { Name = "Herald of Ash", Def = false, ResPct = 25 },
        { Name = "Herald of Thunder", Def = false, ResPct = 25 },
        { Name = "Herald of Purity", Def = false, ResPct = 25 },
        { Name = "Herald of Agony", Def = false, ResPct = 25 },
    }
    local calcs = build.calcsTab.calcs
    local aurasOut = {}
    for _, meta in ipairs(STANDARD_AURAS) do
        local entry = GEM_BY_NAME[meta.Name:lower()]
        if entry and entry.data and entry.data.grantedEffect then
            local ge = entry.data.grantedEffect
            local useLvl = math.min(20, entry.data.naturalMaxLevel or 20)
            local ml = new("ModList"):ModList()
            local ok = pcall(function()
                calcs.mergeSkillInstanceMods(nil, ml, {
                    grantedEffect = ge,
                    level = useLvl,
                    quality = 20,
                    qualityId = "Default"
                })
            end)
            local bv, dl = compileModListTagged(ok and ml or nil, nil, true)
            -- Pride & Skitterbots apply enemy debuffs via aura/minion entities; reflect conservative boss values
            if meta.Name == "Pride" then
                bv.LogMoreHitPhys = bv.LogMoreHitPhys + safeLogMore(25)
                bv.LogMoreBleed = bv.LogMoreBleed + safeLogMore(25)
            elseif meta.Name == "Summon Skitterbots" then
                bv.LogMoreHitGeneric = bv.LogMoreHitGeneric + safeLogMore(15)
                bv.LogMoreAilmentGeneric = bv.LogMoreAilmentGeneric + safeLogMore(15)
            elseif meta.Name == "Precision" then
                bv.IncCrit = bv.IncCrit + 0.58
            elseif meta.Name == "Herald of Agony" then
                bv.PoisonChance = bv.PoisonChance + 0.20
                bv.LogMorePoison = bv.LogMorePoison + safeLogMore(10)
            end
            local lvlTbl = ge.levels and ge.levels[useLvl]
            local rawRes = lvlTbl and tonumber(lvlTbl.manaReservationPercent) or nil
            local rawFlat = lvlTbl and tonumber(lvlTbl.manaReservationFlat) or 0
            -- Guard against Lua's truthy 0: never let a missing/0 reservation field undercount a 50%/25% aura!
            local resPct = (rawRes and rawRes > 0) and rawRes or meta.ResPct
            table.insert(aurasOut, {
                Name = entry.data.name,
                IsDefensive = meta.Def,
                ReservationPct = resPct,
                ReservationFlat20 = rawFlat,
                BaseVec = bv,
                Deltas = dl
            })
        end
    end

    return {
        Success = true,
        Classes = classesOut,
        Nodes = nodesOut,
        Masteries = masteriesOut,
        Auras = aurasOut
    }
end

-- Measures a skill's exact base damage channels, speed, crit, and PoB-compatible supports in 1 fast call.
local function handleSkillBaseProfile(req)
    applySolvedTree(nil, false)
    applyBaselineConfig(req.Baseline, false)

    local equipMap = req.EquippedUniqueRawBySlot or {}
    local mainSl = "Body Armour"
    if req.GrantedByUniqueName and req.GrantedByUniqueName ~= "" then
        local uInfo = getUniqueCatalogInfo(req.GrantedByUniqueName)
        if uInfo then
            local copyMap = {}
            for k, v in pairs(equipMap) do copyMap[k] = v end
            copyMap[uInfo.slot] = uInfo.raw
            equipMap = copyMap
            mainSl = uInfo.slot
        end
    end
    clearAndEquipItems(equipMap, req.WeaponBaseCategory, req.UseTwoHandBaseline, (req.Baseline and req.Baseline.GearTier) or 1, nil, false, req.OffhandMode)

    local gemLvl = (req.Baseline and req.Baseline.GemLevel) or 20
    local gemQual = (req.Baseline and req.Baseline.GemQuality) or 20
    local ok, err = setupSkillGroups(req.SkillGemName, {}, gemLvl, gemQual, mainSl, nil, nil, 0, 1, 1, 0, 1, req.GrantedSkillId, req.GrantedSkillLevel)
    if not ok then
        return { Success = false, Error = err }
    end

    local out, env, cP, cE, cM = fastCalcOutput(nil)
    local probeSpecEnv = (cP and cE) and { cachedPlayerDB = cP, cachedEnemyDB = cE, cachedMinionDB = cM } or nil
    local mainSkill = env and env.player and env.player.mainSkill
    if not mainSkill then
        return { Success = false, Error = "No mainSkill" }
    end
    -- For InbuiltTrigger item-granted skills (e.g. Starfall [Starcaller], Molten Burst [Ngamahu's Flame]) that need
    -- a Melee/Attack trigger driver to fire in PoB's CalcTriggers.lua, attach a baseline Cyclone driver in Body Armour
    -- during profiling so PoB computes exact hit channels, trigger rate, and elasticities!
    if mainSkill.skillTypes and (mainSkill.skillTypes[SkillType.InbuiltTrigger] or mainSkill.skillTypes[SkillType.Triggered]) then
        local initDps = math.max(tonumber(out.CombinedDPS) or 0, tonumber(out.TotalDPS) or 0)
        if initDps < 500 and mainSl ~= "Body Armour" then
            local secDrv = { { SkillGemName = "Cyclone", SupportGemNames = {}, Slot = "Body Armour", IncludeInFullDPS = false } }
            setupSkillGroups(req.SkillGemName, {}, gemLvl, gemQual, mainSl, secDrv, nil, 0, 1, 1, 0, 1, req.GrantedSkillId, req.GrantedSkillLevel)
            out, env, cP, cE, cM = fastCalcOutput(nil)
            probeSpecEnv = (cP and cE) and { cachedPlayerDB = cP, cachedEnemyDB = cE, cachedMinionDB = cM } or nil
            mainSkill = env and env.player and env.player.mainSkill or mainSkill
        end
    end

    local w1 = build.itemsTab.slots["Weapon 1"] and build.itemsTab.items[build.itemsTab.slots["Weapon 1"].selItemId]
    local w1Type = w1 and w1.base and w1.base.type or nil
    local wd = w1 and w1.weaponData and w1.weaponData[1] or nil

    local excludeSet = {}
    if req.ExcludeNames then
        for _, n in ipairs(req.ExcludeNames) do excludeSet[n:lower()] = true end
    end
    local excludeAwakened = req.ExcludeAwakened == true
    local excludeExceptional = req.ExcludeExceptional ~= false

    -- Collect ALL supports compatible with ANY legal weapon class of this skill so C# can dynamically
    -- filter supports against the active EvalContextState.WeaponClass (e.g., unlocking Close Combat on Sword/Axe or Shockwave on Mace/Staff)!
    local skillGe = mainSkill.activeEffect and mainSkill.activeEffect.grantedEffect
    local skillAllowedWeps = skillGe and skillGe.weaponTypes or nil
    local compat = {}
    for _, s in ipairs(VALID_SUPPORT_GEMS) do
        if not excludeSet[s.low]
            and not (excludeAwakened and s.isAwak)
            and not (excludeExceptional and s.isExcep) then
            local weaponOk = true
            if s.weaponTypes then
                if skillAllowedWeps then
                    weaponOk = false
                    for wName, okSk in pairs(skillAllowedWeps) do
                        if okSk and s.weaponTypes[wName] == true then
                            weaponOk = true
                            break
                        end
                    end
                elseif w1Type then
                    weaponOk = s.weaponTypes[w1Type] == true
                end
            end
            if weaponOk and calcLib.canGrantedEffectSupportActiveSkill(s.ge, mainSkill) then
                table.insert(compat, s.name)
            end
        end
    end

    local isAttack = (mainSkill.skillFlags and mainSkill.skillFlags.attack) == true
    local isSpell = (mainSkill.skillFlags and mainSkill.skillFlags.spell) == true
    local isMelee = (mainSkill.skillFlags and mainSkill.skillFlags.melee) == true
    local isProj = (mainSkill.skillFlags and mainSkill.skillFlags.projectile) == true
    local isArea = (mainSkill.skillFlags and mainSkill.skillFlags.area) == true
    local isMinion = (mainSkill.skillFlags and mainSkill.skillFlags.minion) == true
        or (mainSkill.skillTypes and SkillType.Minion and mainSkill.skillTypes[SkillType.Minion] == true and not isAttack)
    local isDoT = (mainSkill.skillTypes and mainSkill.skillTypes[SkillType.DamageOverTime]) == true
    local minionActiveSk = (isMinion and mainSkill.minion and mainSkill.minion.mainSkill) or nil
    if minionActiveSk then
        local msf = minionActiveSk.skillFlags or {}
        isAttack = msf.attack == true
        isSpell = msf.spell == true
        isMelee = msf.melee == true
        isProj = msf.projectile == true
        isArea = msf.area == true
    end
    local cfgSrc = minionActiveSk or mainSkill
    local skillModFlags = toU32((cfgSrc.skillCfg and cfgSrc.skillCfg.flags) or 0)
    local skillKwFlags = toU32((cfgSrc.skillCfg and cfgSrc.skillCfg.keywordFlags) or 0)

    -- Two-actor fiber support: for minion skills, project hit channels, speed, crit, and DPS from out.Minion!
    local b = req.Baseline or {}
    local baseInc = isMinion and 1.0 or (1.0 + (b.BaselineIncDamagePct or 250) / 100.0)
    local actorOut = (isMinion and type(out.Minion) == "table") and out.Minion or out
    local critC = (tonumber(actorOut.CritChance) or tonumber(out.CritChance) or 0) / 100.0
    local norm = math.max(0.1, baseInc)

    local hitSrc = (actorOut.PhysicalHitAverage or actorOut.FireHitAverage or actorOut.ColdHitAverage or actorOut.LightningHitAverage or actorOut.ChaosHitAverage)
        and actorOut or (actorOut.MainHand or actorOut)

    local physHit  = (tonumber(hitSrc.PhysicalHitAverage)  or 0) / norm
    local fireHit  = (tonumber(hitSrc.FireHitAverage)      or 0) / norm
    local coldHit  = (tonumber(hitSrc.ColdHitAverage)      or 0) / norm
    local lightHit = (tonumber(hitSrc.LightningHitAverage) or 0) / norm
    local chaosHit = (tonumber(hitSrc.ChaosHitAverage)     or 0) / norm

    -- Recover true added damage effectiveness from PoB's activeEffect grantedEffectLevel
    local gel = mainSkill.activeEffect and mainSkill.activeEffect.grantedEffectLevel
    local addedEff = (gel and gel.damageEffectiveness)
        or (mainSkill.skillData and mainSkill.skillData.damageEffectiveness)
        or 1.0

    local skillTypesArr = {}
    if mainSkill.skillTypes then
        for st, okSt in pairs(mainSkill.skillTypes) do
            if okSt and type(st) == "number" then
                table.insert(skillTypesArr, st)
            end
        end
    end

    local gemTagsArr = {}
    local gd = mainSkill.activeEffect and mainSkill.activeEffect.gemData
    if gd and gd.tags then
        for tagName, okTag in pairs(gd.tags) do
            if okTag and type(tagName) == "string" then
                table.insert(gemTagsArr, tagName:lower())
            end
        end
    elseif mainSkill.skillTypes then
        -- Item-granted skills (e.g. Death Aura, Icestorm) lack gemData; synthesize semantic tags from PoB SkillTypes!
        local st = mainSkill.skillTypes
        if st[SkillType.Spell] then table.insert(gemTagsArr, "spell") end
        if st[SkillType.Attack] then table.insert(gemTagsArr, "attack") end
        if st[SkillType.Area] then table.insert(gemTagsArr, "area") end
        if st[SkillType.Duration] then table.insert(gemTagsArr, "duration") end
        if st[SkillType.DamageOverTime] then table.insert(gemTagsArr, "dot") end
        if st[SkillType.Physical] then table.insert(gemTagsArr, "physical") end
        if st[SkillType.Fire] then table.insert(gemTagsArr, "fire") end
        if st[SkillType.Cold] then table.insert(gemTagsArr, "cold") end
        if st[SkillType.Lightning] then table.insert(gemTagsArr, "lightning") end
        if st[SkillType.Chaos] then table.insert(gemTagsArr, "chaos") end
        if st[SkillType.Aura] or st[SkillType.AuraAffectsEnemies] then table.insert(gemTagsArr, "aura") end
    end

    local isRetal = (mainSkill.skillTypes and SkillType.Retaliation and mainSkill.skillTypes[SkillType.Retaliation]) == true
    local baseSpeed = isMinion
        and (tonumber(actorOut.Speed) or tonumber(out.Speed) or 1.0)
        or ((tonumber(out.Speed) or 1.0) / (1.0 + (b.BaselineIncSpeedPct or 40) / 100.0))
    local baseCrit = isMinion
        and critC
        or (critC / math.max(1.0, 1.0 + (b.BaselineIncCritPct or 200) / 100.0))
    local minionCombDps = (type(out.Minion) == "table" and (tonumber(out.Minion.CombinedDPS) or tonumber(out.Minion.TotalDPS))) or 0
    local baseCombDps = math.max(tonumber(out.FullDPS) or 0, tonumber(out.CombinedDPS) or tonumber(out.TotalDPS) or 0, minionCombDps)

    -- Self-aware skill-intrinsic Jacobian probe (zero hardcoding!):
    -- Measures exact dimensionless log-log elasticity d(ln DPS) / d(ln Stat) for core character resources & attributes
    -- (and actor-tagged Minion:* elasticities on the two-actor minion fiber!).
    local statElasticities = {}
    if baseCombDps > 10 then
        local calcs = build.calcsTab and build.calcsTab.calcs
        if calcs then
            local singleBaseDps = isMinion and math.max(10.0, minionCombDps > 0 and minionCombDps or baseCombDps) or baseCombDps
            local logBaseDps = math.log(singleBaseDps)
            if isMinion then
                local minionProbes = {
                    { "MinionDamage", "Damage", "INC", 100 },
                    { "MinionSpeed",  "Speed",  "INC", 50  },
                    { "MinionLife",   "Life",   "INC", 100 },
                }
                for _, mp in ipairs(minionProbes) do
                    local key, mName, mType, delta = mp[1], mp[2], mp[3], mp[4]
                    local okP, envP = pcall(calcs.initEnv, build, "CALCULATOR", nil, probeSpecEnv)
                    if okP and envP and envP.player and envP.player.modDB and modLib and modLib.createMod then
                        envP.player.modDB:NewMod("MinionModifier", "LIST", { mod = modLib.createMod(mName, mType, delta, "SkillElasticityProbe") }, "SkillElasticityProbe")
                        local okRun = pcall(calcs.perform, envP)
                        if okRun and envP.player.output then
                            local outP = envP.player.output
                            local dpsP = (type(outP.Minion) == "table" and (tonumber(outP.Minion.CombinedDPS) or tonumber(outP.Minion.TotalDPS))) or tonumber(outP.CombinedDPS) or 0
                            if dpsP > 10 then
                                local dLogDps = math.log(dpsP) - logBaseDps
                                local dLogStat = math.log(1.0 + delta / 100.0)
                                local elas = dLogDps / math.max(0.05, dLogStat)
                                if elas > 0.04 or elas < -0.04 then
                                    statElasticities[key] = math.max(-2.0, math.min(3.0, elas))
                                end
                            end
                        end
                    end
                end
            else
                local probeAxes = {
                    { "Life",         "Life",         "BASE", 500,  tonumber(out.Life) or 0 },
                    { "EnergyShield", "EnergyShield", "BASE", 500,  tonumber(out.EnergyShield) or 0 },
                    { "Mana",         "Mana",         "BASE", 400,  tonumber(out.Mana) or 0 },
                    { "Armour",       "Armour",       "BASE", 2000, tonumber(out.Armour) or 0 },
                    { "Evasion",      "Evasion",      "BASE", 2000, tonumber(out.Evasion) or 0 },
                    { "Str",          "Str",          "BASE", 120,  tonumber(out.Str) or 0 },
                    { "Dex",          "Dex",          "BASE", 120,  tonumber(out.Dex) or 0 },
                    { "Int",          "Int",          "BASE", 120,  tonumber(out.Int) or 0 },
                }
                for _, pa in ipairs(probeAxes) do
                    local key, mName, mType, delta, baseStat = pa[1], pa[2], pa[3], pa[4], pa[5]
                    local okP, envP = pcall(calcs.initEnv, build, "CALCULATOR", nil, probeSpecEnv)
                    if okP and envP and envP.player and envP.player.modDB then
                        envP.player.modDB:NewMod(mName, mType, delta, "SkillElasticityProbe")
                        local okRun = pcall(calcs.perform, envP)
                        if okRun and envP.player.output then
                            local outP = envP.player.output
                            local dpsP = tonumber(outP.CombinedDPS) or tonumber(outP.TotalDPS) or 0
                            local statP = tonumber(outP[key]) or 0
                            if dpsP > 10 and statP > baseStat + 1 then
                                local effBase = math.max(baseStat, 100.0)
                                local dLogDps = math.log(dpsP) - logBaseDps
                                local dLogStat = math.log(math.max(statP, effBase + 1.0) / effBase)
                                if dLogStat > 0.01 then
                                    local elas = dLogDps / dLogStat
                                    if elas > 0.04 or elas < -0.04 then
                                        statElasticities[key] = math.max(-2.0, math.min(3.0, elas))
                                    end
                                end
                            end
                        end
                    end
                end
            end
        end
    end

    local isTriggered = (mainSkill.skillFlags and mainSkill.skillFlags.triggered == true)
        or (mainSkill.skillTypes and (mainSkill.skillTypes[SkillType.Triggered] or mainSkill.skillTypes[SkillType.InbuiltTrigger])) == true
    local isTotem = (mainSkill.skillFlags and mainSkill.skillFlags.totem == true) == true
    local isBrand = (mainSkill.skillFlags and mainSkill.skillFlags.brand == true) == true
    local isTrap = (mainSkill.skillFlags and mainSkill.skillFlags.trap == true) == true
    local isMine = (mainSkill.skillFlags and mainSkill.skillFlags.mine == true) == true
    local baseDur = tonumber(out.Duration) or 0
    local baseCd = tonumber(out.SkillCooldown) or 0
    local actionCost = 1.0
    if isTriggered or (isMinion and baseDur <= 0.1) then
        actionCost = 0.0
    elseif isTotem or isBrand or isMinion or (isDoT and baseDur >= 1.5) or baseCd >= 1.5 then
        local cycle = math.max(baseDur, baseCd, 1.5)
        local castSec = 1.0 / math.max(0.5, tonumber(out.Speed) or 1.5)
        actionCost = math.min(0.40, castSec / cycle)
    end

    return {
        Success = true,
        SkillName = req.SkillGemName,
        WeaponBaseCategory = req.WeaponBaseCategory or "Staff",
        UseTwoHandBaseline = req.UseTwoHandBaseline == true,
        IsAttack = isAttack,
        IsSpell = isSpell,
        IsMelee = isMelee,
        IsProjectile = isProj,
        IsArea = isArea,
        IsDoT = isDoT,
        IsMinion = isMinion,
        IsRetaliation = isRetal,
        IsTriggered = isTriggered,
        IsTotem = isTotem,
        IsBrand = isBrand,
        IsTrap = isTrap,
        IsMine = isMine,
        BaseDuration = baseDur,
        BaseCooldown = baseCd,
        ActionCostPerSec = actionCost,
        GrantedByUniqueName = req.GrantedByUniqueName or "",
        GrantedSkillId = req.GrantedSkillId or "",
        GrantedSkillLevel = tonumber(req.GrantedSkillLevel) or 0,
        SkillModFlags = skillModFlags,
        SkillKeywordFlags = skillKwFlags,
        SkillTypes = skillTypesArr,
        GemTags = gemTagsArr,
        BasePhysHit = physHit,
        BaseFireHit = fireHit,
        BaseColdHit = coldHit,
        BaseLightHit = lightHit,
        BaseChaosHit = chaosHit,
        BaseSpeed = math.max(0.2, baseSpeed),
        BaseCritChance = math.max(0.0, math.min(0.5, baseCrit)),
        AddedDamageEffectiveness = math.max(0.1, addedEff),
        BasePoisonChance = (tonumber(out.PoisonChance) or 0) / 100.0,
        BaseIgniteChance = (tonumber(out.IgniteChance) or 0) / 100.0,
        BaseBleedChance = (tonumber(out.BleedChance) or 0) / 100.0,
        BaseCombinedDps = baseCombDps,
        BaselineWeaponPhysAvg = wd and (((wd.PhysicalMin or 0) + (wd.PhysicalMax or 0)) * 0.5) or 0,
        BaselineWeaponAps = wd and (wd.AttackRate or 1.3) or 1.3,
        BaselineWeaponCrit = wd and ((wd.CritChance or 7.0) / 100.0) or 0.07,
        StatDpsElasticities = statElasticities,
        CompatibleSupports = compat
    }
end

-- Automated live PoB Mod-Coverage Census: measures exact compilation coverage across all Supports,
-- Uniques, Passive Tree nodes, and Ascendancies, and surfaces top unhandled mod names/conditions.
local function handleAuditModCoverage()
    local function bump(tbl, key, example)
        local e = tbl[key]
        if not e then e = { c = 0, ex = {} }; tbl[key] = e end
        e.c = e.c + 1
        if #e.ex < 3 then
            local dup = false
            for _, x in ipairs(e.ex) do if x == example then dup = true break end end
            if not dup then table.insert(e.ex, example) end
        end
    end

    local function topN(tbl, n)
        local arr = {}
        for k, v in pairs(tbl) do
            table.insert(arr, { Key = k, Count = v.c, Examples = v.ex })
        end
        table.sort(arr, function(a, b) return a.Count > b.Count end)
        local out = {}
        for i = 1, math.min(n, #arr) do table.insert(out, arr[i]) end
        return out
    end

    local function inspectModList(ml, srcLabel, isAsc, b)
        if not ml then return end
        for _, mod in ipairs(ml) do
            if mod and mod.name then
                b.total = b.total + 1
                local bv, dl, es = compileModListTagged({ mod }, "Body Armour", false, isAsc)
                local handled = (#dl > 0) or (#es > 0)
                if not handled then
                    for _, val in pairs(bv) do
                        if type(val) == "number" and val ~= 0 then handled = true break end
                    end
                end
                if handled then
                    b.handled = b.handled + 1
                else
                    local dropReason = nil
                    for i = 1, #mod do
                        local cond = mod[i]
                        if type(cond) == "table" and cond.type then
                            local ct = cond.type
                            if ct == "Condition" or ct == "ActorCondition" or ct == "EnemyCondition" then
                                local vn = cond.var
                                if vn and not COND_VAR_MAP[vn] and not ALWAYS_ACTIVE_COND_VARS[vn] then
                                    bump(b.dropCondVar, (cond.neg and "!" or "") .. tostring(vn), srcLabel)
                                    dropReason = "condVar"
                                end
                            elseif ct == "Global" or ct == "SlotName" or ct == "SkillName" or ct == "StatThreshold"
                                or ct == "SkillType" or ct == "ModFlagOr" or ct == "KeywordFlagAnd"
                                or ct == "SocketedIn" or ct == "GlobalEffect" or ct == "DistanceRamp"
                                or ct == "PerStat" or ct == "PercentStat" or ct == "Multiplier" or ct == "MultiplierThreshold" then
                                -- handled cond type
                            else
                                bump(b.dropCondType, tostring(ct), srcLabel)
                                dropReason = "condType"
                            end
                        end
                    end
                    if not dropReason then
                        bump(b.dropModName, tostring(mod.name) .. "|" .. tostring(mod.type), srcLabel)
                    end
                end
            end
        end
    end

    local function mkB() return { total = 0, handled = 0, dropModName = {}, dropCondVar = {}, dropCondType = {} } end
    local bSup, bUni, bTree, bAsc = mkB(), mkB(), mkB(), mkB()

    local calcs = build.calcsTab.calcs
    for _, gem in pairs(data.gems) do
        local ge = gem.grantedEffect
        if ge and ge.support and gem.name then
            local ml = new("ModList"):ModList()
            pcall(function()
                calcs.mergeSkillInstanceMods(nil, ml, {
                    grantedEffect = ge,
                    level = math.min(20, gem.naturalMaxLevel or 20),
                    quality = 20,
                    qualityId = "Default"
                })
            end)
            inspectModList(ml, gem.name, false, bSup)
        end
    end

    for cat, rawList in pairs(data.uniques) do
        if type(rawList) == "table" and cat ~= "flask" and cat ~= "jewel" and cat ~= "tincture" and cat ~= "graft" and cat ~= "fishing" then
            for _, rawText in ipairs(rawList) do
                if type(rawText) == "string" then
                    local item = getOrCreateItem("Rarity: UNIQUE\n" .. rawText)
                    if item and item.title then
                        local srcMods = item.modList or (item.slotModList and item.slotModList[1])
                        inspectModList(srcMods, item.title, false, bUni)
                    end
                end
            end
        end
    end

    local tree = build.spec.tree
    for id, node in pairs(tree.nodes) do
        if type(id) == "number" and node and not node.isProxy and not node.isBlighted and not node.isOnlyImage and node.modList then
            if node.ascendancyName and node.ascendancyName ~= "" then
                inspectModList(node.modList, node.ascendancyName .. ":" .. (node.dn or ""), true, bAsc)
            elseif node.type ~= "Mastery" then
                inspectModList(node.modList, node.dn or tostring(id), false, bTree)
            end
        end
    end

    local function pack(b)
        return {
            Total = b.total,
            Handled = b.handled,
            CoveragePct = b.total > 0 and math.floor(b.handled / b.total * 1000) / 10 or 0,
            TopDroppedModName = topN(b.dropModName, 12),
            TopDroppedCondVar = topN(b.dropCondVar, 10),
            TopDroppedCondType = topN(b.dropCondType, 8),
        }
    end

    return {
        Success = true,
        Supports = pack(bSup),
        Uniques = pack(bUni),
        Tree = pack(bTree),
        Ascendancy = pack(bAsc)
    }
end

-- =============================================================================
-- PO-AGNOSTIC ALGEBRAIC IR EXPORTER + IN-PROCESS LOCAL JACOBIAN ORACLE
-- Exports PoB's raw parsed ModList entries, SkillType bitmasks, and native
-- ModEldritch / WatchersEye pools without lossy fixed-struct flattening.
-- =============================================================================
local function resolveModLineMidpoint(line)
    if type(line) ~= "string" then return "" end
    -- Replace "(min-max)" ranges with exact midpoint value (integer when bounds are integers)
    return (line:gsub("%((%-?%d+%.?%d*)%-(%-?%d+%.?%d*)%)", function(a, b)
        local na, nb = tonumber(a), tonumber(b)
        if not na or not nb then return a end
        local mid = (na + nb) * 0.5
        if a:find("%.") or b:find("%.") then
            return string.format("%.2f", mid):gsub("%.?0+$", "")
        end
        return tostring(math.floor(mid + 0.5))
    end))
end

local function handleExportAlgebraicIR()
    local calcs = build.calcsTab.calcs
    local statList, statMap = {}, {}
    local tagList, tagMap = {}, {}

    local function internStat(s)
        if type(s) ~= "string" or s == "" then return -1 end
        local id = statMap[s]
        if not id then
            id = #statList
            statList[id + 1] = s
            statMap[s] = id
        end
        return id
    end

    local function internTag(s)
        if type(s) ~= "string" or s == "" then return -1 end
        local id = tagMap[s]
        if not id then
            id = #tagList
            tagList[id + 1] = s
            tagMap[s] = id
        end
        return id
    end

    local OP_MAP = {
        BASE = 0, INC = 1, MORE = 2, FLAG = 3,
        OVERRIDE = 4, MIN = 5, MAX = 6, LIST = 7
    }

    local function extractAtomsFromModList(ml, requireGlobalEffect)
        local atoms = {}
        if type(ml) ~= "table" then return atoms end
        for i = 1, #ml do
            local mod = ml[i]
            if type(mod) == "table" and type(mod.name) == "string" and mod.name ~= "" then
                -- Two-actor fiber unwrap: project MinionModifier nested mods onto actor-tagged "Minion:<Stat>" atoms!
                local effName = mod.name
                local effMod = mod
                local isMinionWrap = false
                if mod.name == "MinionModifier" and type(mod.value) == "table" and type(mod.value.mod) == "table" then
                    local innerM = mod.value.mod
                    if type(innerM.name) == "string" and innerM.name ~= "" and OP_MAP[innerM.type or ""] ~= nil then
                        effName = "Minion:" .. innerM.name
                        effMod = innerM
                        isMinionWrap = true
                    end
                end
                local op = OP_MAP[effMod.type or ""]
                if op ~= nil then
                    local val = 0
                    if op == 3 then -- FLAG
                        val = (effMod.value == false) and 0 or 1
                    elseif type(effMod.value) == "number" then
                        val = effMod.value
                    elseif type(effMod.value) == "table" and type(effMod.value.mod) == "table" then
                        -- Nested LIST mod (e.g., ExtraSupport, SkillData, GrantedSkill)
                        local inner = effMod.value.mod
                        if type(inner.name) == "string" and type(inner.value) == "number" then
                            val = inner.value
                        end
                    end

                    -- Preserve primary coupling tag (PerStat / Multiplier / Condition / StatThreshold / Limit)
                    -- plus automatic generic detection of PoB GlobalEffect debuffs & ConvertTo / GainAs / TakenAs morphisms
                    local cKind = 0
                    local srcTag = ""
                    local divisor = 1
                    local negated = false
                    local isEnemyDebuff = false
                    local hasGlobalEffect = isMinionWrap

                    for ti = 1, #mod do
                        local t = mod[ti]
                        if type(t) == "table" and type(t.type) == "string" then
                            local tt = t.type
                            if tt == "GlobalEffect" then
                                hasGlobalEffect = true
                                if t.effectType == "Curse" or t.effectType == "Debuff" or t.effectType == "AuraDebuff" then
                                    isEnemyDebuff = true
                                end
                            elseif (tt == "PerStat" or tt == "PercentStat") and type(t.stat) == "string" then
                                cKind = 1
                                srcTag = t.stat
                                divisor = tonumber(t.div) or (tt == "PercentStat" and 100 or 1)
                                if tt == "PercentStat" and tonumber(t.percent) then
                                    val = (val == 0 and 1 or val) * tonumber(t.percent)
                                end
                                break
                            elseif tt == "Multiplier" then
                                cKind = 2
                                srcTag = type(t.var) == "string" and t.var
                                    or (type(t.varList) == "table" and tostring(t.varList[1] or "") or "")
                                divisor = tonumber(t.div) or 1
                                break
                            elseif tt == "Condition" or tt == "ActorCondition" then
                                cKind = 3
                                srcTag = type(t.var) == "string" and t.var
                                    or (type(t.varList) == "table" and tostring(t.varList[1] or "") or "")
                                negated = (t.neg == true)
                            elseif tt == "StatThreshold" and type(t.stat) == "string" then
                                cKind = 4
                                srcTag = t.stat
                                divisor = tonumber(t.threshold) or 1
                                negated = (t.upper == true)
                            elseif tt == "Limit" and type(t.limitVar) == "string" then
                                if cKind == 0 then
                                    cKind = 7
                                    srcTag = t.limitVar
                                end
                            end
                        end
                    end
                    if isEnemyDebuff and not effName:find("^Enemy:", 1) and not effName:find("^Minion:", 1) then
                        effName = "Enemy:" .. effName
                    end

                    -- Generic PoB morphism patterns (zero entity names): ConvertTo / GainAs / TakenAs
                    if cKind == 0 then
                        local fromA, toB = mod.name:match("^([A-Za-z]+)DamageConvertTo([A-Za-z]+)$")
                        if fromA and toB then
                            cKind = 5
                            srcTag = fromA .. "->" .. toB
                        else
                            fromA, toB = mod.name:match("^([A-Za-z]+)DamageGainAs([A-Za-z]+)$")
                            if fromA and toB then
                                cKind = 6
                                srcTag = fromA .. "->" .. toB
                            else
                                fromA, toB = mod.name:match("^([A-Za-z]+)DamageTakenAs([A-Za-z]+)$")
                                if fromA and toB then
                                    cKind = 6
                                    srcTag = "Taken:" .. fromA .. "->" .. toB
                                end
                            end
                        end
                    end

                    -- Sanitize non-finite Lua numbers (math.huge / NaN) so dkjson never emits null for numeric fields
                    if type(val) ~= "number" or val ~= val or val == math.huge or val == -math.huge then val = 0 end
                    if type(divisor) ~= "number" or divisor ~= divisor or divisor == math.huge or divisor == -math.huge or divisor == 0 then divisor = 1 end

                    -- Skip local-to-self skill mods when exporting UtilityGem global buffs/debuffs (e.g. Portal cast speed!)
                    -- Skip zero-value non-FLAG/non-LIST noise
                    if (not requireGlobalEffect or hasGlobalEffect) and (op == 3 or op == 4 or op == 7 or val ~= 0) then
                        -- Extract LIST sub-tag if useful (e.g. skillId or support name)
                        if op == 7 and srcTag == "" and type(mod.value) == "table" then
                            local hint = mod.value.skillName or mod.value.skillId or mod.value.name or mod.value.key
                            if type(hint) == "string" then srcTag = hint end
                        end
                        table.insert(atoms, {
                            S = internStat(effName),
                            O = op,
                            V = val,
                            F = toU32(effMod.flags or 0),
                            K = toU32(effMod.keywordFlags or 0),
                            C = cKind,
                            T = internTag(srcTag),
                            D = divisor,
                            N = negated
                        })
                    end
                end
            end
        end
        return atoms
    end

    local function parseLineToAtoms(line)
        if not modLib or not modLib.parseMod then return {} end
        local ok, ml = pcall(modLib.parseMod, line)
        if not ok or type(ml) ~= "table" then return {} end
        return extractAtomsFromModList(ml)
    end

    local function collectSkillTypeIds(tbl)
        local arr = {}
        if type(tbl) ~= "table" then return arr end
        -- Distinguish array-form ({ SkillType.Spell, SkillType.OR, ... }) from map-form ({ [SkillType.Attack] = true })
        -- NOTE: In Lua, #{ [1] = true } == 1, so check type(tbl[1]) == "number"!
        if type(tbl[1]) == "number" then
            for i = 1, #tbl do
                if type(tbl[i]) == "number" then table.insert(arr, tbl[i]) end
            end
        else
            for k, v in pairs(tbl) do
                if type(k) == "number" and v == true then table.insert(arr, k) end
            end
            table.sort(arr)
        end
        return arr
    end

    local skillTypeNames = {}
    if SkillType then
        for name, id in pairs(SkillType) do
            if type(id) == "number" and type(name) == "string" then
                skillTypeNames[tostring(id)] = name
            end
        end
    end

    local entities = {}

    -- 1. All PoB Gems (Active, Support, Aura, Utility — strictly from data.gems + SkillTypes)
    local seenGem = {}
    for gemId, gem in pairs(data.gems or {}) do
        local ge = gem.grantedEffect
        if ge and gem.name and not gem.name:find("^Vaal ") and not seenGem[gem.name] then
            seenGem[gem.name] = true
            local st = ge.skillTypes or {}
            local kind
            if ge.support then
                local ge2 = gem.secondaryGrantedEffect
                if isDisallowedSupportGem(gem, ge) then
                    -- Preserve unary & binary trigger/proxy/automation supports (including CoC / CwC secondaryGrantedEffect!)
                    -- as TransformSupport so C_PoB discovers all execution graphs purely from SkillTypes
                    local hasAddTypes = (type(ge.addSkillTypes) == "table" and next(ge.addSkillTypes) ~= nil)
                        or (type(ge2) == "table" and type(ge2.addSkillTypes) == "table" and next(ge2.addSkillTypes) ~= nil)
                    kind = hasAddTypes and "TransformSupport" or nil
                else
                    kind = "SupportGem"
                end
            elseif st[SkillType.Aura] == true and not (st[SkillType.Damage] == true or st[SkillType.Attack] == true or st[SkillType.DamageOverTime] == true) then
                kind = "AuraGem"
            elseif (st[SkillType.Attack] == true or st[SkillType.Spell] == true)
                and (st[SkillType.Damage] == true or st[SkillType.Attack] == true or st[SkillType.DamageOverTime] == true or st[SkillType.CausesBurning] == true)
                and not (st[SkillType.Curse] == true or st[SkillType.AppliesCurse] == true or st[SkillType.Guard] == true or st[SkillType.Warcry] == true or (st[SkillType.Travel] == true and not st[SkillType.Damage])) then
                kind = "ActiveSkill"
            else
                kind = "UtilityGem"
            end

            if kind then
                local ml = new("ModList"):ModList()
                local useLvl = math.min(20, gem.naturalMaxLevel or 20)
                local ok = pcall(function()
                    calcs.mergeSkillInstanceMods(nil, ml, {
                        grantedEffect = ge,
                        level = useLvl,
                        quality = 20,
                        qualityId = "Default"
                    })
                end)
                local weps = {}
                if ge.weaponTypes then
                    for wn, allow in pairs(ge.weaponTypes) do
                        if allow then table.insert(weps, wn) end
                    end
                    table.sort(weps)
                end
                local ge2 = gem.secondaryGrantedEffect
                local usePayloadGe = (kind == "TransformSupport" and type(ge2) == "table" and type(ge2.addSkillTypes) == "table" and next(ge2.addSkillTypes) ~= nil)
                table.insert(entities, {
                    Id = gemId,
                    Name = gem.name,
                    Kind = kind,
                    SubKind = usePayloadGe and "BinaryTrigger" or (ge.plusVersionOf or ""),
                    Slot = "",
                    Group = (ge.color == 1 and "Str") or (ge.color == 2 and "Dex") or (ge.color == 3 and "Int") or "",
                    Tier = 0,
                    NodeId = 0,
                    RawLine = "",
                    WeaponTypes = weps,
                    -- For BinaryTrigger supports (e.g. CoC / CwC), SkillTypes carries the Driver skill requirement (Attack / Channel)
                    SkillTypes = usePayloadGe and collectSkillTypeIds(ge.requireSkillTypes) or collectSkillTypeIds(ge.skillTypes),
                    RequireSkillTypes = collectSkillTypeIds(usePayloadGe and ge2.requireSkillTypes or ge.requireSkillTypes),
                    ExcludeSkillTypes = collectSkillTypeIds(usePayloadGe and ge2.excludeSkillTypes or ge.excludeSkillTypes),
                    AddSkillTypes = collectSkillTypeIds(usePayloadGe and ge2.addSkillTypes or ge.addSkillTypes),
                    Atoms = ok and extractAtomsFromModList(ml, kind == "UtilityGem") or {}
                })
            end
        end
    end

    -- 2. All PoB Equippable Uniques (raw parsed ModList from PoB Item constructor)
    local seenUni = {}
    for category, list in pairs(data.uniques or {}) do
        if type(list) == "table" and category ~= "flask" and category ~= "jewel" and category ~= "tincture" and category ~= "graft" and category ~= "fishing" then
            for _, raw in ipairs(list) do
                if type(raw) == "string" then
                    local item = getOrCreateItem("Rarity: UNIQUE\n" .. raw)
                    if item and item.title and item.base and not seenUni[item.title] then
                        local slotName, _, itemClass = mapBaseTypeToSlot(item.baseName, item.base)
                        if slotName then
                            seenUni[item.title] = true
                            local srcMods = item.modList or (item.slotModList and item.slotModList[1])
                            local atoms = extractAtomsFromModList(srcMods)
                            if item.slotModList and item.slotModList[1] and item.slotModList[1] ~= srcMods then
                                local extra = extractAtomsFromModList(item.slotModList[1])
                                for _, a in ipairs(extra) do table.insert(atoms, a) end
                            end
                            table.insert(entities, {
                                Id = "unique:" .. item.title,
                                Name = item.title,
                                Kind = "UniqueItem",
                                SubKind = itemClass or "",
                                Slot = slotName,
                                Group = category,
                                Tier = 0,
                                NodeId = 0,
                                RawLine = "",
                                WeaponTypes = {},
                                SkillTypes = {},
                                RequireSkillTypes = {},
                                ExcludeSkillTypes = {},
                                AddSkillTypes = {},
                                Atoms = atoms
                            })

                            -- Also export item-granted damaging skills (e.g. Blood Sacrament [Relic of the Pact],
                            -- Death Aura [Death's Oath], Icestorm [The Whispering Ice]) into AlgebraicUniverse
                            -- with their exact PoB SkillTypes & ModAtoms!
                            if type(item.grantedSkills) == "table" and data.skills then
                                for _, gs in ipairs(item.grantedSkills) do
                                    local sid = type(gs) == "table" and gs.skillId or nil
                                    local ge = sid and data.skills[sid] or nil
                                    if ge and ge.name and not ge.support then
                                        local st = ge.skillTypes or {}
                                        local isAtk = st[SkillType.Attack] == true
                                        local isSp = st[SkillType.Spell] == true
                                        local isDmg = st[SkillType.Damage] == true or isAtk or st[SkillType.DamageOverTime] == true or st[SkillType.CausesBurning] == true
                                        local isMin = st[SkillType.Minion] == true or st[SkillType.CreatesMinion] == true
                                        local isCur = st[SkillType.Curse] == true or st[SkillType.AppliesCurse] == true
                                        local isGrd = st[SkillType.Guard] == true
                                        local isWc = st[SkillType.Warcry] == true
                                        local dispName = ge.name .. " [" .. item.title .. "]"
                                        if isDmg and (isAtk or isSp) and not isMin and not isCur and not isGrd and not isWc and not seenGem[dispName] then
                                            seenGem[dispName] = true
                                            local mlG = new("ModList"):ModList()
                                            local okG = pcall(function()
                                                calcs.mergeSkillInstanceMods(nil, mlG, {
                                                    grantedEffect = ge,
                                                    level = tonumber(gs.level) or 20,
                                                    quality = 0,
                                                    qualityId = "Default"
                                                })
                                            end)
                                            table.insert(entities, {
                                                Id = "ItemSkill:" .. sid .. ":" .. item.title,
                                                Name = dispName,
                                                Kind = "ActiveSkill",
                                                SubKind = "ItemGranted",
                                                Slot = slotName,
                                                Group = item.title,
                                                Tier = 0,
                                                NodeId = 0,
                                                RawLine = "",
                                                WeaponTypes = {},
                                                SkillTypes = collectSkillTypeIds(st),
                                                RequireSkillTypes = {},
                                                ExcludeSkillTypes = {},
                                                AddSkillTypes = {},
                                                Atoms = okG and extractAtomsFromModList(mlG) or {}
                                            })
                                        end
                                    end
                                end
                            end
                        end
                    end
                end
            end
        end
    end

    -- 3. Passive Tree Nodes (Keystones, Ascendancy Notables, Regular Notables) + Mastery Effects
    local spec = build and build.spec
    local tree = spec and spec.tree
    if tree and tree.nodes then
        local seenMastery = {}
        for _, node in pairs(tree.nodes) do
            if type(node) == "table" and node.id and node.name then
                local isAsc = (node.ascendancyName ~= nil and node.ascendancyName ~= "")
                local nType = node.type
                if nType == "Keystone" or (nType == "Notable" and isAsc) or nType == "Notable" then
                    local atoms = extractAtomsFromModList(node.modList)
                    if #atoms > 0 or nType == "Keystone" then
                        table.insert(entities, {
                            Id = "node:" .. tostring(node.id),
                            Name = node.name,
                            Kind = nType == "Keystone" and "Keystone" or (isAsc and "AscendancyNode" or "PassiveNode"),
                            SubKind = nType,
                            Slot = "",
                            Group = node.ascendancyName or "",
                            Tier = 0,
                            NodeId = tonumber(node.id) or 0,
                            RawLine = node.sd and table.concat(node.sd, " | ") or "",
                            WeaponTypes = {},
                            SkillTypes = {},
                            RequireSkillTypes = {},
                            ExcludeSkillTypes = {},
                            AddSkillTypes = {},
                            Atoms = atoms
                        })
                    end
                elseif nType == "Mastery" and type(node.masteryEffects) == "table" then
                    for _, eff in ipairs(node.masteryEffects) do
                        local eid = tonumber(eff.effect) or 0
                        if eid > 0 and not seenMastery[eid] then
                            seenMastery[eid] = true
                            local desc = eff.stats and table.concat(eff.stats, "; ") or ""
                            local atoms = {}
                            if eff.stats then
                                for _, stLine in ipairs(eff.stats) do
                                    local aList = parseLineToAtoms(stLine)
                                    for _, a in ipairs(aList) do table.insert(atoms, a) end
                                end
                            end
                            if #atoms > 0 then
                                table.insert(entities, {
                                    Id = "mastery:" .. tostring(eid),
                                    Name = desc,
                                    Kind = "MasteryEffect",
                                    SubKind = node.name or "",
                                    Slot = "",
                                    Group = node.name or "",
                                    Tier = 0,
                                    NodeId = eid,
                                    RawLine = desc,
                                    WeaponTypes = {},
                                    SkillTypes = {},
                                    RequireSkillTypes = {},
                                    ExcludeSkillTypes = {},
                                    AddSkillTypes = {},
                                    Atoms = atoms
                                })
                            end
                        end
                    end
                end
            end
        end
    end

    -- 3b. Native PoB Cluster Jewel Notables (tree.clusterNodeMap) — ZERO hardcoded names!
    if tree and type(tree.clusterNodeMap) == "table" then
        local seenCluster = {}
        for cName, cNode in pairs(tree.clusterNodeMap) do
            if type(cNode) == "table" and cNode.type == "Notable" and cNode.name and not seenCluster[cNode.name] then
                seenCluster[cNode.name] = true
                local atoms = extractAtomsFromModList(cNode.modList)
                if #atoms > 0 then
                    table.insert(entities, {
                        Id = "cluster:" .. tostring(cNode.name),
                        Name = cNode.name,
                        Kind = "ClusterNotable",
                        SubKind = "Notable",
                        Slot = "Jewel",
                        Group = "ClusterJewel",
                        Tier = 0,
                        NodeId = tonumber(cNode.id) or 0,
                        RawLine = cNode.sd and table.concat(cNode.sd, " | ") or "",
                        WeaponTypes = {},
                        SkillTypes = {},
                        RequireSkillTypes = {},
                        ExcludeSkillTypes = {},
                        AddSkillTypes = {},
                        Atoms = atoms
                    })
                end
            end
        end
    end

    -- 4. Native PoB Eldritch Implicits (ModEldritch.lua) — Tier 3 & Tier 4 legal armour slots, ZERO hardcoded strings!
    local ELDRITCH_SLOT_MAP = {
        body_armour = "Body Armour",
        helmet = "Helmet",
        gloves = "Gloves",
        boots = "Boots"
    }
    if data.itemMods and type(data.itemMods.Eldritch) == "table" then
        for modId, modDef in pairs(data.itemMods.Eldritch) do
            if type(modDef) == "table" and (modDef.type == "Exarch" or modDef.type == "Eater") and type(modDef[1]) == "string" then
                -- Extract numeric tier suffix (1..6 where 3 = Grand/Mid, 4 = Exceptional/High attainable without Orb of Conflict)
                local tierNum = tonumber(tostring(modId):match("(%d+)$")) or 0
                if tierNum == 3 or tierNum == 4 then
                    -- Skip Presence-conditional variants so we never pad conditional Pinnacle/Unique Presence boss numbers unfairly unless unconditional
                    local rawLine = resolveModLineMidpoint(modDef[1])
                    local isPresence = rawLine:find("in your Presence", 1, true) ~= nil
                    if not isPresence and type(modDef.weightKey) == "table" and type(modDef.weightVal) == "table" then
                        local atoms = parseLineToAtoms(rawLine)
                        if #atoms > 0 then
                            for idx = 1, #modDef.weightKey do
                                local wk = modDef.weightKey[idx]
                                local wv = tonumber(modDef.weightVal[idx]) or 0
                                local mappedSlot = ELDRITCH_SLOT_MAP[wk]
                                if mappedSlot and wv > 0 then
                                    table.insert(entities, {
                                        Id = "eldritch:" .. tostring(modId) .. ":" .. mappedSlot,
                                        Name = tostring(modId),
                                        Kind = "EldritchImplicit",
                                        SubKind = modDef.type, -- "Exarch" or "Eater"
                                        Slot = mappedSlot,
                                        Group = modDef.group or "",
                                        Tier = tierNum,
                                        NodeId = 0,
                                        RawLine = rawLine,
                                        WeaponTypes = {},
                                        SkillTypes = {},
                                        RequireSkillTypes = {},
                                        ExcludeSkillTypes = {},
                                        AddSkillTypes = {},
                                        Atoms = atoms
                                    })
                                end
                            end
                        end
                    end
                end
            end
        end
    end

    -- 5. Native PoB Watcher's Eye Mods (WatchersEye.lua) — ZERO hardcoded mod strings or aura names!
    if data.itemMods and type(data.itemMods.WatchersEye) == "table" then
        for modId, modDef in pairs(data.itemMods.WatchersEye) do
            if type(modDef) == "table" and type(modDef[1]) == "string" then
                local rawLine = resolveModLineMidpoint(modDef[1])
                local atoms = parseLineToAtoms(rawLine)
                if #atoms > 0 then
                    -- Extract the required Aura directly from the parsed mod's Condition tag (e.g., AffectedByHatred)
                    local reqAura = ""
                    for _, a in ipairs(atoms) do
                        if a.C == 3 and a.T >= 0 then
                            local tStr = tagList[a.T + 1] or ""
                            local auraTag = tStr:match("^AffectedBy(.+)$")
                            if auraTag then reqAura = auraTag; break end
                        end
                    end
                    table.insert(entities, {
                        Id = "weye:" .. tostring(modId),
                        Name = tostring(modId),
                        Kind = "WatchersEyeMod",
                        SubKind = reqAura,
                        Slot = "Jewel",
                        Group = modDef.group or "",
                        Tier = 0,
                        NodeId = 0,
                        RawLine = rawLine,
                        WeaponTypes = {},
                        SkillTypes = {},
                        RequireSkillTypes = {},
                        ExcludeSkillTypes = {},
                        AddSkillTypes = {},
                        Atoms = atoms
                    })
                end
            end
        end
    end

    return {
        Success = true,
        StatTable = statList,
        TagTable = tagList,
        SkillTypeNames = skillTypeNames,
        Entities = entities
    }
end

-- Fast In-Process Local Jacobian Oracle: computes exact d(log FullDPS)/dm, d(log eHP)/dm,
-- and d(log MaxHit)/dm across PoB's core ModDB stat basis in ~5-10 ms inside LuaJIT!
local SENSITIVITY_PROBES = {
    -- Key, ModName, ModType, StepDelta, Flags, KeywordFlags
    { "Damage:INC", "Damage", "INC", 25, 0, 0 },
    { "PhysicalDamage:INC", "PhysicalDamage", "INC", 25, 0, 0 },
    { "FireDamage:INC", "FireDamage", "INC", 25, 0, 0 },
    { "ColdDamage:INC", "ColdDamage", "INC", 25, 0, 0 },
    { "LightningDamage:INC", "LightningDamage", "INC", 25, 0, 0 },
    { "ChaosDamage:INC", "ChaosDamage", "INC", 25, 0, 0 },
    { "ElementalDamage:INC", "ElementalDamage", "INC", 25, 0, 0 },
    { "SpellDamage:INC", "Damage", "INC", 25, ModFlag.Spell, 0 },
    { "AttackDamage:INC", "Damage", "INC", 25, ModFlag.Attack, 0 },
    { "DotDamage:INC", "Damage", "INC", 25, ModFlag.Dot, 0 },
    { "Speed:INC", "Speed", "INC", 15, 0, 0 },
    { "CritChance:INC", "CritChance", "INC", 50, 0, 0 },
    { "CritChance:BASE", "CritChance", "BASE", 1.5, 0, 0 },
    { "CritMultiplier:BASE", "CritMultiplier", "BASE", 30, 0, 0 },
    { "PhysicalMin:BASE", "PhysicalMin", "BASE", 40, 0, 0 },
    { "FireMin:BASE", "FireMin", "BASE", 40, 0, 0 },
    { "ColdMin:BASE", "ColdMin", "BASE", 40, 0, 0 },
    { "LightningMin:BASE", "LightningMin", "BASE", 40, 0, 0 },
    { "ChaosMin:BASE", "ChaosMin", "BASE", 40, 0, 0 },
    { "FirePenetration:BASE", "FirePenetration", "BASE", 10, 0, 0 },
    { "ColdPenetration:BASE", "ColdPenetration", "BASE", 10, 0, 0 },
    { "LightningPenetration:BASE", "LightningPenetration", "BASE", 10, 0, 0 },
    { "ChaosPenetration:BASE", "ChaosPenetration", "BASE", 10, 0, 0 },
    { "DotMultiplier:BASE", "DotMultiplier", "BASE", 15, 0, 0 },
    { "Accuracy:INC", "Accuracy", "INC", 30, 0, 0 },
    { "AuraEffect:INC", "AuraEffect", "INC", 15, 0, 0 },
    { "ManaReservationEfficiency:INC", "ManaReservationEfficiency", "INC", 12, 0, 0 },
    { "Life:INC", "Life", "INC", 15, 0, 0 },
    { "Life:BASE", "Life", "BASE", 100, 0, 0 },
    { "EnergyShield:INC", "EnergyShield", "INC", 15, 0, 0 },
    { "EnergyShield:BASE", "EnergyShield", "BASE", 100, 0, 0 },
    { "Armour:INC", "Armour", "INC", 25, 0, 0 },
    { "Evasion:INC", "Evasion", "INC", 25, 0, 0 },
    { "SpellSuppressionChance:BASE", "SpellSuppressionChance", "BASE", 15, 0, 0 },
    { "BlockChance:BASE", "BlockChance", "BASE", 8, 0, 0 },
    { "SpellBlockChance:BASE", "SpellBlockChance", "BASE", 8, 0, 0 },
    { "FireResistMax:BASE", "FireResistMax", "BASE", 2, 0, 0 },
    { "ColdResistMax:BASE", "ColdResistMax", "BASE", 2, 0, 0 },
    { "LightningResistMax:BASE", "LightningResistMax", "BASE", 2, 0, 0 },
    { "Str:BASE", "Str", "BASE", 50, 0, 0 },
    { "Dex:BASE", "Dex", "BASE", 50, 0, 0 },
    { "Int:BASE", "Int", "BASE", 50, 0, 0 },
    { "Mana:INC", "Mana", "INC", 20, 0, 0 },
    { "PowerChargesMax:BASE", "PowerChargesMax", "BASE", 1, 0, 0 },
    { "FrenzyChargesMax:BASE", "FrenzyChargesMax", "BASE", 1, 0, 0 },
    { "EnduranceChargesMax:BASE", "EnduranceChargesMax", "BASE", 1, 0, 0 },
    -- Enemy-debuff & two-actor minion/gem-level probes (for cotangent pullback onto Curses, Marks, Debuffs, Minions, +GemLevel)
    { "Enemy:FireResist:BASE", "Enemy:FireResist", "BASE", -15, 0, 0 },
    { "Enemy:ColdResist:BASE", "Enemy:ColdResist", "BASE", -15, 0, 0 },
    { "Enemy:LightningResist:BASE", "Enemy:LightningResist", "BASE", -15, 0, 0 },
    { "Enemy:ChaosResist:BASE", "Enemy:ChaosResist", "BASE", -15, 0, 0 },
    { "Enemy:DamageTaken:INC", "Enemy:DamageTaken", "INC", 15, 0, 0 },
    { "Enemy:PhysicalDamageTaken:INC", "Enemy:PhysicalDamageTaken", "INC", 15, 0, 0 },
    { "Enemy:ProjectileDamageTaken:INC", "Enemy:ProjectileDamageTaken", "INC", 15, 0, 0 },
    { "Minion:Damage:INC", "Minion:Damage", "INC", 25, 0, 0 },
    { "Minion:Speed:INC", "Minion:Speed", "INC", 15, 0, 0 },
    { "GemLevel:BASE", "GemProperty", "LIST", 1, 0, 0 }
}

local function handleCalcSensitivity(req)
    local calcs = build.calcsTab.calcs
    local useCurrent = req.UseCurrentBuild == true

    if not useCurrent and req.SkillGemName and req.SkillGemName ~= "" then
        local b = req.Baseline or {}
        local solvedTree = req.SolvedTree
        local equipped = req.EquippedUniqueRawBySlot or {}
        if solvedTree then
            applySolvedTree(solvedTree, false)
        end
        clearAndEquipItems(equipped, req.WeaponBaseCategory or "Staff", req.UseTwoHandBaseline ~= false, b.GearTier or 1, solvedTree, false, req.OffhandMode or "")
        local auras = solvedTree and solvedTree.AuraGemNames or {}
        local enlLvl = solvedTree and solvedTree.AuraEnlightenLevel or 0
        setupSkillGroups(req.SkillGemName, req.SupportGemNames or {}, b.GemLevel or 20, b.GemQuality or 20, req.MainSkillSlot or "Body Armour", req.SecondaryGroups or {}, auras, req.MainSkillStageCount or 0, req.MainSkillCount or 1, req.MainActiveSkillIndex or 1, enlLvl, b.GearTier or 1, req.GrantedSkillId or "", req.GrantedSkillLevel or 0)
        applyBaselineConfig(b, solvedTree ~= nil, solvedTree, equipped)
    end

    local sensSpecEnv = nil
    local function evalOutput(extraName, extraType, extraVal, extraFlags, extraKw)
        local useSpecEnv = extraName and (extraName ~= "GemProperty") and sensSpecEnv or nil
        local mainGemObj = nil
        local origMainLvl = nil
        if extraName == "GemProperty" and build.skillsTab and build.skillsTab.socketGroupList then
            local g1 = build.skillsTab.socketGroupList[1]
            if g1 and g1.gemList and g1.gemList[1] then
                mainGemObj = g1.gemList[1]
                origMainLvl = mainGemObj.level
                mainGemObj.level = (origMainLvl or 20) + extraVal
            end
        end
        local env, cP, cE, cM = calcs.initEnv(build, "CALCULATOR", nil, useSpecEnv)
        if mainGemObj and origMainLvl ~= nil then
            mainGemObj.level = origMainLvl
        end
        if not extraName and cP and cE then
            sensSpecEnv = {
                env = env,
                cachedPlayerDB = cP,
                cachedEnemyDB = cE,
                cachedMinionDB = cM,
                accelerate = { nodeAlloc = true, requirementsItems = true, requirementsGems = true, skills = true }
            }
        end
        if extraName and extraName ~= "GemProperty" then
            if extraName:find("^Enemy:", 1) and env.enemy and env.enemy.modDB then
                local eStat = extraName:sub(7)
                env.enemy.modDB:NewMod(eStat, extraType, extraVal, "SensitivityProbe", extraFlags or 0, extraKw or 0)
            elseif extraName:find("^Minion:", 1) and env.minion and env.minion.modDB then
                local mStat = extraName:sub(8)
                env.minion.modDB:NewMod(mStat, extraType, extraVal, "SensitivityProbe", extraFlags or 0, extraKw or 0)
            else
                local mdb = env.player.modDB
                mdb:NewMod(extraName, extraType, extraVal, "SensitivityProbe", extraFlags or 0, extraKw or 0)
                -- Mirror Min -> Max for flat added damage probes so average damage rises by exactly extraVal
                if extraName:find("Min$", 1) then
                    local maxName = extraName:gsub("Min$", "Max")
                    mdb:NewMod(maxName, extraType, extraVal, "SensitivityProbe", extraFlags or 0, extraKw or 0)
                end
            end
        end
        calcs.perform(env)
        local out = env.player.output
        local dps = math.max(1.0, tonumber(out.FullDPS) or tonumber(out.CombinedDPS) or tonumber(out.TotalDPS) or 1.0)
        local ehp = math.max(1.0, tonumber(out.TotalEHP) or 1.0)
        local physMH = math.max(1.0, tonumber(out.PhysicalMaximumHitTaken) or 1.0)
        local eleMH = math.max(1.0, math.min(
            tonumber(out.FireMaximumHitTaken) or 1e9,
            tonumber(out.ColdMaximumHitTaken) or 1e9,
            tonumber(out.LightningMaximumHitTaken) or 1e9))
        if eleMH >= 1e8 then eleMH = physMH end
        return dps, ehp, math.min(physMH, eleMH), out, env.player.mainSkill
    end

    local baseDps, baseEhp, baseMh, baseOut, mainSk = evalOutput(nil)
    -- Clamp overshot multi-stage reservation skills to max physically legal stage count before sensitivity probes
    local msSrc = mainSk and mainSk.activeEffect and mainSk.activeEffect.srcInstance
    local msTypes = mainSk and mainSk.skillTypes
    local msFlags = mainSk and mainSk.skillFlags
    if mainSk and msSrc and msFlags and msFlags.multiStage and msTypes and SkillType.HasReservation and msTypes[SkillType.HasReservation]
        and (not msSrc.skillStageCount or msSrc.skillStageCount <= 0)
        and (tonumber(baseOut.LifeReservedPercent) or 0) >= 100 then
        local skResPct = tonumber(mainSk.skillData and mainSk.skillData.LifeReservedPercent) or 0
        local stagesUsed = (tonumber(mainSk.activeStageCount) or 0) + 1
        if skResPct > 0 and stagesUsed > 1 then
            local perStagePct = skResPct / stagesUsed
            local maxLegalStages = math.max(1, math.floor(99.9 / perStagePct))
            if maxLegalStages < stagesUsed then
                msSrc.skillStageCount = maxLegalStages
                baseDps, baseEhp, baseMh, baseOut, mainSk = evalOutput(nil)
            end
        end
    end
    local logBaseDps = math.log(baseDps)
    local logBaseEhp = math.log(baseEhp)
    local logBaseMh = math.log(baseMh)

    -- Exact zero-loss pruning of provably-inactive axes using PoB's own baseline skillFlags & output
    local sf = (mainSk and mainSk.skillFlags) or {}
    local isAtk = sf.attack == true
    local isSp = sf.spell == true
    local hasDot = (tonumber(baseOut.TotalDotDPS) or 0) > 1 or (tonumber(baseOut.PoisonDPS) or 0) > 1 or (tonumber(baseOut.IgniteDPS) or 0) > 1 or (tonumber(baseOut.BleedDPS) or 0) > 1
    local hasEs = (tonumber(baseOut.EnergyShield) or 0) >= 80
    local hasLife = (tonumber(baseOut.Life) or 0) > 10
    local hasArm = (tonumber(baseOut.Armour) or 0) >= 80
    local hasEva = (tonumber(baseOut.Evasion) or 0) >= 80
    local hasBlk = (tonumber(baseOut.EffectiveBlockChance) or tonumber(baseOut.BlockChance) or 0) >= 1
    local isMinionSk = sf.minion == true or (tonumber(baseOut.Minion and baseOut.Minion.CombinedDPS) or 0) > 1
    local isProjSk = sf.projectile == true

    local dpsGrad, ehpGrad, mhGrad = {}, {}, {}
    for _, p in ipairs(SENSITIVITY_PROBES) do
        local key, mName, mType, delta, mFlags, mKw = p[1], p[2], p[3], p[4], p[5], p[6]
        local skip =
            (key == "SpellDamage:INC" and not isSp)
            or ((key == "AttackDamage:INC" or key == "Accuracy:INC") and not isAtk)
            or ((key == "DotDamage:INC" or key == "DotMultiplier:BASE") and not hasDot)
            or ((key == "Life:INC" or key == "Life:BASE") and not hasLife)
            or (key == "EnergyShield:INC" and not hasEs)
            or (key == "Armour:INC" and not hasArm)
            or (key == "Evasion:INC" and not hasEva)
            or ((key == "BlockChance:BASE" or key == "SpellBlockChance:BASE") and not hasBlk)
            or ((key == "Minion:Damage:INC" or key == "Minion:Speed:INC") and not isMinionSk)
            or (key == "Enemy:ProjectileDamageTaken:INC" and not isProjSk)
        if not skip then
            local okP, d1, e1, m1 = pcall(evalOutput, mName, mType, delta, mFlags, mKw)
            if okP and d1 then
                local gD = (math.log(d1) - logBaseDps) / delta
                local gE = (math.log(e1) - logBaseEhp) / delta
                local gM = (math.log(m1) - logBaseMh) / delta
                if math.abs(gD) > 1e-6 then dpsGrad[key] = gD end
                if math.abs(gE) > 1e-6 then ehpGrad[key] = gE end
                if math.abs(gM) > 1e-6 then mhGrad[key] = gM end
            end
        end
    end

    return {
        Success = true,
        BaseDps = baseDps,
        BaseEhp = baseEhp,
        BaseMinMaxHit = baseMh,
        DpsPerUnit = dpsGrad,
        EhpPerUnit = ehpGrad,
        MaxHitPerUnit = mhGrad
    }
end

local DISPATCH_EVAL_COUNT = 0

function pob_dispatch(jsonReq)
    local req, _, decErr = dkjson.decode(jsonReq)
    if not req then
        return dkjson.encode({ Success = false, Error = "JSON decode failed: " .. tostring(decErr) })
    end

    local cmd = req.Cmd
    local ok, res = pcall(function()
        if cmd == "catalog" then
            return handleCatalog()
        elseif cmd == "eval" then
            return handleEval(req)
        elseif cmd == "batch_eval" then
            return handleBatchEval(req)
        elseif cmd == "compat_supports" then
            return handleCompatibleSupports(req)
        elseif cmd == "batch_screen_supports" then
            return handleBatchScreenSupports(req)
        elseif cmd == "batch_screen_uniques" then
            return handleBatchScreenUniques(req)
        elseif cmd == "export_mod_features" then
            return handleExportModFeatures()
        elseif cmd == "export_tree_data" then
            return handleExportTreeData()
        elseif cmd == "export_algebraic_ir" then
            return handleExportAlgebraicIR()
        elseif cmd == "calc_sensitivity" then
            return handleCalcSensitivity(req)
        elseif cmd == "skill_base_profile" then
            return handleSkillBaseProfile(req)
        elseif cmd == "set_imported_build" then
            return handleSetImportedBuild(req)
        elseif cmd == "clear_imported_build" then
            return handleClearImportedBuild()
        elseif cmd == "audit_mod_coverage" then
            return handleAuditModCoverage()
        else
            return { Success = false, Error = "Unknown command: " .. tostring(cmd) }
        end
    end)

    local encoded
    if not ok then
        encoded = dkjson.encode({ Success = false, Error = tostring(res) })
    else
        encoded = dkjson.encode(res)
    end
    res = nil
    req = nil

    -- Release bulky temporary tables after heavy exports, and run lightweight incremental GC during eval bursts
    if cmd == "catalog" or cmd == "export_mod_features" or cmd == "export_tree_data" or cmd == "export_algebraic_ir" then
        collectgarbage("collect")
    elseif cmd == "eval" or cmd == "batch_eval" then
        DISPATCH_EVAL_COUNT = DISPATCH_EVAL_COUNT + 1
        if DISPATCH_EVAL_COUNT >= 80 then
            DISPATCH_EVAL_COUNT = 0
            collectgarbage("step", 200)
        end
    end

    return encoded
end

-- Immediately reclaim PoB startup parse temporaries before serving requests
collectgarbage("collect")
