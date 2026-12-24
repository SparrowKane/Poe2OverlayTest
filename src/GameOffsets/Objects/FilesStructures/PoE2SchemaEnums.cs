// Generated from PoE2 schema.min.json (version 7).
namespace GameOffsets.Objects.FilesStructures;

/// <summary>PoE2 schema enum <c>FlaskType</c> (indexing=1).</summary>
public enum FlaskType
{
    Life = 1,
    Mana = 2,
    Hybrid = 3,
    Utility = 4,
}

/// <summary>PoE2 schema enum <c>ItemClassFlags</c> (indexing=0).</summary>
public enum ItemClassFlags
{
    Weapon = 0,
    OneHand = 1,
    Melee = 2,
    OffHand = 3,
    Flask = 4,
    Armour = 5,
    Jewellery = 6,
    Currency = 7,
}

/// <summary>PoE2 schema enum <c>PassiveSkillSizes</c> (indexing=1).</summary>
public enum PassiveSkillSize
{
    Attribute = 1,
    Small = 2,
    Notable = 3,
    Keystone = 4,
}

/// <summary>PoE2 schema enum <c>PassiveSkillTypes</c> (indexing=0).</summary>
public enum PassiveSkillType
{
    PassiveTree = 0,
    AtlasTree = 1,
    GenesisTree = 2,
}

/// <summary>PoE2 schema enum <c>StatSemantics</c> (indexing=1).</summary>
public enum StatSemantic
{
    Percent = 1,
    OverrideValue = 2,
    Value = 3,
    Flag = 4,
    OverridePercent = 5,
    Permyriad = 6,
    OverridePermyriad = 7,
}

/// <summary>PoE2 schema enum <c>StatInterpolationTypes</c> (indexing=1).</summary>
public enum StatInterpolationType
{
    Constant = 1,
    Linear = 2,
    Exponential = 3,
}

/// <summary>PoE2 schema enum <c>ActiveSkillTargetTypes</c> (indexing=1).</summary>
public enum ActiveSkillTargetType
{
    TargetableGround = 1,
    Enemy = 2,
    WalkableGround = 3,
    AnywhereSelfTarget = 4,
    Item = 5,
    Corpse = 6,
    NoLineOfSight = 8,
    BehindMonster = 9,
    SelfOrigin = 10,
    RotateToTarget = 11,
}

/// <summary>PoE2 schema enum <c>ModDomains</c> (indexing=1).</summary>
public enum ModDomain
{
    Item = 1,
    Flask = 2,
    Monster = 3,
    Chest = 4,
    Area = 5,
    SanctumRelic = 7,
    Crafted = 9,
    BaseJewel = 10,
    Atlas = 11,
    Leaguestone = 12,
    AbyssJewel = 13,
    MapDevice = 14,
    Dummy = 15,
    Delve = 16,
    DelveArea = 17,
    SynthesisA = 18,
    SynthesisGlobals = 19,
    SynthesisBonus = 20,
    AfflictionJewel = 21,
    HeistArea = 22,
    HeistNpc = 23,
    HeistTrinket = 24,
    Watchstone = 25,
    Veiled = 26,
    ExpeditionRelic = 27,
    Unveiled = 28,
    EldritchAltar = 29,
    Sentinel = 30,
    MemoryLine = 31,
    SanctumSpecial = 32,
    CrucibleMap = 33,
    Tincture = 34,
    AnimalCharm = 35,
    NecropolisMonster = 36,
    Idol = 37,
    Graft = 38,
    DeepwaterChart = 39,
    DeepwaterBorder = 40,
    Mercenary = 41,
    DucatCrafted = 42,
    HarvestTree = 43,
    LegionMonolith = 44,
}

/// <summary>PoE2 schema enum <c>ModGenerationType</c> (indexing=1).</summary>
public enum ModGenerationType
{
    Prefix = 1,
    Suffix = 2,
    Unique = 3,
    Nemesis = 4,
    Corrupted = 5,
    Bloodlines = 6,
    Torment = 7,
    Tempest = 8,
    Talisman = 9,
    Enchantment = 10,
    Essence = 11,
    Bestiary = 13,
    DelveArea = 14,
    SynthesisA = 15,
    SynthesisGlobals = 16,
    SynthesisBonus = 17,
    Blight = 18,
    BlightTower = 19,
    MonsterAffliction = 20,
    FlaskEnchantmentEnkindling = 21,
    FlaskEnchantmentInstilling = 22,
    ExpeditionLogbook = 23,
    ScourgeUpside = 24,
    ScourgeDownside = 25,
    ScourgeMap = 26,
    ExarchImplicit = 28,
    EaterImplicit = 29,
    WeaponTree = 31,
    WeaponTreeRecombined = 32,
    AzmeriEmpoweredMonster = 33,
    NecropolisHaunted = 34,
    NecropolisDevoted = 35,
    MemoryAltar = 36,
    DeepwaterVoyagePlanner = 37,
}
