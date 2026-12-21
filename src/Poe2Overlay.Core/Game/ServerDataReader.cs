using GameOffsets.Objects.States.InGameState;
using Poe2Overlay.Core.Entities.Components;
using Poe2Overlay.Core.Memory;

namespace Poe2Overlay.Core.Game;

/// <summary>Live-verified PoE2 player inventory ids observed via <c>serverdata</c>.</summary>
public enum InventoryId
{
    MainInventory = 1,
    BodyArmour = 2,
    Weapon = 3,
    Offhand = 4,
    Flask = 12,
    SkillGems = 47,
    InnateSkills = 75,
}

/// <summary>One item inside a player inventory or flask slot, read from <see cref="InventoryItemStruct"/>.</summary>
public sealed record InventoryItemInfo(
    nint Address,
    nint ItemEntityAddress,
    int SlotX,
    int SlotY,
    int EndX,
    int EndY,
    string Path,
    string DisplayName,
    int StackSize,
    int Charges,
    int ChargesPerUse,
    RePoEBaseItem? RePoE)
{
    public int Width => Math.Max(0, EndX - SlotX);
    public int Height => Math.Max(0, EndY - SlotY);
}

/// <summary>One inventory container from <see cref="ServerDataStructure.PlayerInventories"/>.</summary>
public sealed record InventoryInfo(
    int InventoryId,
    nint Address,
    int Columns,
    int Rows,
    int ServerRequestCounter,
    IReadOnlyList<InventoryItemInfo> Items);

/// <summary>Immutable snapshot of the local player's <see cref="ServerDataStructure"/> and inventories.</summary>
public sealed record ServerDataSnapshot(
    nint Address,
    nint PlayerServerDataAddress,
    IReadOnlyList<InventoryInfo> Inventories)
{
    public InventoryInfo? GetInventory(int inventoryId)
    {
        foreach (var inv in Inventories)
            if (inv.InventoryId == inventoryId) return inv;
        return null;
    }

    public InventoryInfo? GetInventory(InventoryId id) => GetInventory((int)id);
}

/// <summary>
/// Reads <see cref="ServerDataOffsets"/>, <see cref="ServerDataStructure"/>, and <see cref="InventoryStruct"/>
/// using GH2's typed structs. Read-only and defensive: invalid pointers or implausible vector sizes fail soft.
/// </summary>
public static class ServerDataReader
{
    private const int MaxPlayerServerData = 16;
    private const int MaxInventories = 128;
    private const int MaxItemsPerInventory = 256;

    private static readonly int PlayerInfoAt = Layout.Off<AreaInstanceOffsets>(nameof(AreaInstanceOffsets.PlayerInfo), 0x5C8);
    private static readonly int ServerDataPtrAt = Layout.Off<LocalPlayerStruct>(nameof(LocalPlayerStruct.ServerDataPtr), 0x00);
    private static readonly int PlayerServerDataVecAt = Layout.Off<ServerDataOffsets>(nameof(ServerDataOffsets.PlayerServerDataPtr), 0x48);
    private static readonly int PlayerInventoriesVecAt = Layout.Off<ServerDataStructure>(nameof(ServerDataStructure.PlayerInventories), 0x320);
    private static readonly int ItemListVecAt = Layout.Off<InventoryStruct>(nameof(InventoryStruct.ItemList), 0x170);

    public static ServerDataSnapshot? Read(MemoryReader memory, GameReader reader)
    {
        var area = reader.ReadAreaInstance();
        return area == 0 ? null : ReadFromAreaInstance(memory, reader, area);
    }

    public static ServerDataSnapshot? ReadFromAreaInstance(MemoryReader memory, GameReader reader, nint areaInstance)
    {
        if (areaInstance == 0) return null;

        var serverDataPtr = memory.ReadPointer(areaInstance + PlayerInfoAt + ServerDataPtrAt);
        if (serverDataPtr == 0) return null;

        var playerSdVec = memory.ReadStdVector<nint>(serverDataPtr + PlayerServerDataVecAt, MaxPlayerServerData);
        if (playerSdVec.Length == 0 || playerSdVec.Length > MaxPlayerServerData) return null;

        var playerSd = playerSdVec[0];
        if (playerSd == 0) return null;

        var invArray = memory.ReadStdVector<InventoryArrayStruct>(playerSd + PlayerInventoriesVecAt, MaxInventories);
        if (invArray.Length > MaxInventories) return null;

        var inventories = new List<InventoryInfo>(invArray.Length);
        foreach (var entry in invArray)
        {
            var invPtr = entry.InventoryPtr0;
            if (invPtr == 0 && entry.InventoryPtr1 != 0)
            {
                var pre = memory.Read<PreInventoryStruct>(entry.InventoryPtr1);
                invPtr = pre.ptr;
            }
            if (invPtr == 0) continue;

            var inv = memory.Read<InventoryStruct>(invPtr);
            if (inv.TotalBoxes.X is < 0 or > 64 || inv.TotalBoxes.Y is < 0 or > 64) continue;

            var itemPtrs = memory.ReadStdVector<nint>(invPtr + ItemListVecAt, MaxItemsPerInventory);
            if (itemPtrs.Length > MaxItemsPerInventory) continue;

            var items = new List<InventoryItemInfo>();
            var seen = new HashSet<nint>();
            foreach (var itemStructPtr in itemPtrs)
            {
                if (itemStructPtr == 0 || !seen.Add(itemStructPtr)) continue;
                var slot = memory.Read<InventoryItemStruct>(itemStructPtr);
                if (slot.Item == 0) continue;

                var view = reader.ReadEntity(slot.Item);
                var path = view?.Path ?? string.Empty;
                var displayName = string.Empty;
                var stackSize = 0;
                var charges = 0;
                var chargesPerUse = 0;
                RePoEBaseItem? repoe = null;

                if (view is not null)
                {
                    if (view.Components.TryGetValue("Base", out var baseAddr) && baseAddr != 0)
                    {
                        var row = memory.ReadPointer(baseAddr + Layout.Off<GameOffsets.Objects.Components.BaseOffsets>(nameof(GameOffsets.Objects.Components.BaseOffsets.DisplayNameRowPtr), 0x10));
                        if (row != 0)
                        {
                            var text = memory.ReadPointer(row + GameOffsets.Objects.Components.BaseOffsets.DisplayNameOffset);
                            if (text != 0) displayName = memory.ReadUtf16(text, 128);
                        }
                        var metaRow = memory.ReadPointer(baseAddr + Layout.Off<GameOffsets.Objects.Components.BaseOffsets>(nameof(GameOffsets.Objects.Components.BaseOffsets.BaseItemTypesRowPtr), 0x18));
                        if (metaRow != 0)
                        {
                            var idPtr = memory.ReadPointer(metaRow);
                            if (idPtr != 0)
                            {
                                var metaId = memory.ReadUtf16(idPtr, 128);
                                if (metaId.Length == 0) metaId = memory.ReadUtf8(idPtr, 128);
                                if (metaId.Length > 0) RePoEData.TryGetBaseItem(metaId, out repoe);
                            }
                        }
                    }

                    if (repoe is null && path.Length > 0)
                        RePoEData.TryGetBaseItem(path, out repoe);
                    if (repoe is null && displayName.Length > 0)
                        RePoEData.TryFindBaseItemByName(displayName, out repoe);
                    if (displayName.Length == 0 && repoe is not null)
                        displayName = repoe.Name;

                    if (view.Components.TryGetValue("Stack", out var stackAddr) && stackAddr != 0)
                        stackSize = memory.Read<int>(stackAddr + Layout.Off<GameOffsets.Objects.Components.StackOffsets>(nameof(GameOffsets.Objects.Components.StackOffsets.Count), 0x18));

                    if (view.Components.TryGetValue("Charges", out var chargesAddr) && chargesAddr != 0)
                    {
                        charges = memory.Read<int>(chargesAddr + Layout.Off<GameOffsets.Objects.Components.ChargesOffsets>(nameof(GameOffsets.Objects.Components.ChargesOffsets.current), 0x18));
                        var internalPtr = memory.ReadPointer(chargesAddr + Layout.Off<GameOffsets.Objects.Components.ChargesOffsets>(nameof(GameOffsets.Objects.Components.ChargesOffsets.ChargesInternalPtr), 0x10));
                        if (internalPtr != 0)
                            chargesPerUse = memory.Read<GameOffsets.Objects.Components.ChargesInternalStruct>(internalPtr).PerUseCharges;
                    }
                }

                items.Add(new InventoryItemInfo(
                    itemStructPtr, slot.Item,
                    slot.SlotStart.X, slot.SlotStart.Y,
                    slot.SlotEnd.X, slot.SlotEnd.Y,
                    path, displayName, stackSize, charges, chargesPerUse, repoe));
            }

            inventories.Add(new InventoryInfo(entry.InventoryId, invPtr, inv.TotalBoxes.X, inv.TotalBoxes.Y, inv.ServerRequestCounter, items));
        }

        return new ServerDataSnapshot(serverDataPtr, playerSd, inventories);
    }
}
