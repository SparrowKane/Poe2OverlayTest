using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Entities.Components;

namespace Poe2Overlay.Core.Game;

/// <summary>
/// Everything known about one item, as returned by <c>GameController.GetItemInfo</c>. <see cref="Slot"/> is the
/// player inventory holding it, or null (for example a ground drop). Width and Height are 0, and BaseName is empty,
/// when they could not be read.
/// </summary>
public sealed record ItemDetails(
    nint Address,
    string Path,
    string BaseName,
    int Width,
    int Height,
    Rarity Rarity,
    InventoryId? Slot,
    IReadOnlyList<ItemMod> Mods,
    IReadOnlyList<GrantedSkill> GrantedSkills,
    BaseItemTypeInfo? BaseItemType,
    RePoEBaseItem? RePoE);
