using Poe2Overlay.Core.Entities;

namespace ExileCore2.Shared.Enums;

/// <summary>
/// Subset of ExileCore2's EntityType, filled from what Poe2Overlay can classify (see <see cref="EntityKind"/>, which is a heuristic
/// based on the metadata path). Add members here when a ported plugin needs one that is missing.
/// </summary>
public enum EntityType
{
    Error,
    None,
    Monster,
    Npc,
    Player,
    Chest,
    WorldItem,
    Terrain,
    Portal,
    Shrine,
    AreaTransition,
}

/// <summary>Monster/item rarity (matches ExileCore2's MonsterRarity).</summary>
public enum MonsterRarity
{
    White = 0,
    Magic = 1,
    Rare = 2,
    Unique = 3,
    Error = 10000,
}

internal static class MonsterRarityMap
{
    public static MonsterRarity From(Rarity rarity) => rarity switch
    {
        Rarity.Magic => MonsterRarity.Magic,
        Rarity.Rare => MonsterRarity.Rare,
        Rarity.Unique => MonsterRarity.Unique,
        _ => MonsterRarity.White,
    };
}

internal static class EntityTypeMap
{
    public static EntityType From(EntityKind kind) => kind switch
    {
        EntityKind.Monster => EntityType.Monster,
        EntityKind.Npc => EntityType.Npc,
        EntityKind.Player => EntityType.Player,
        EntityKind.Chest => EntityType.Chest,
        EntityKind.WorldItem => EntityType.WorldItem,
        EntityKind.Terrain => EntityType.Terrain,
        EntityKind.Portal => EntityType.Portal,
        EntityKind.Shrine => EntityType.Shrine,
        EntityKind.AreaTransition => EntityType.AreaTransition,
        _ => EntityType.None,
    };
}
