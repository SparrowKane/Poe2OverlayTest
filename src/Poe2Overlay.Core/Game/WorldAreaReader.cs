using GameOffsets.Objects.FilesStructures;
using GameOffsets.Objects.States;
using GameOffsets.Objects.States.InGameState;
using Poe2Overlay.Core.Memory;
using Poe2Overlay.Core.Offsets;

namespace Poe2Overlay.Core.Game;

/// <summary>Static area metadata read from WorldAreas.dat via InGameState -> WorldData, enriched with RePoE when loaded.</summary>
public sealed record WorldAreaInfo(
    string Id,
    string Name,
    int Act,
    bool IsTown,
    bool HasWaypoint,
    int AreaLevel = 0,
    IReadOnlyList<string>? Tags = null,
    bool IsMapArea = false,
    int MaxLevel = 0,
    ushort Hash16 = 0);

/// <summary>
/// Reads the current area's <see cref="WorldAreaDatOffsets"/> row using GH2's typed structs.
/// Validates pointers and strings defensively because WorldAreaDetailsPtr and CameraStructurePtr
/// share offset 0x98 in the GH2 layout and may differ across client patches.
/// </summary>
public static class WorldAreaReader
{
    private static readonly int WorldDataAt = Layout.Off<InGameStateOffset>(nameof(InGameStateOffset.WorldData), 0x328);
    private static readonly int AreaDetailsAt = Layout.Off<WorldDataOffset>(nameof(WorldDataOffset.WorldAreaDetailsPtr), 0x98);
    private static readonly int AreaRowAt = Layout.Off<WorldAreaDetailsStruct>(nameof(WorldAreaDetailsStruct.WorldAreaDetailsRowPtr), 0xA8);

    public static WorldAreaInfo? Read(MemoryReader memory, GameReader reader)
    {
        var state = reader.ReadStates();
        if (state is null || !state.InGameActive || state.InGameState == 0) return null;
        return ReadFromInGameState(memory, state.InGameState);
    }

    public static WorldAreaInfo? ReadFromInGameState(MemoryReader memory, nint inGameState)
    {
        if (inGameState == 0) return null;

        var worldData = memory.ReadPointer(inGameState + WorldDataAt);
        if (worldData == 0) return null;

        var details = memory.ReadPointer(worldData + AreaDetailsAt);
        if (details == 0) return null;

        var rowPtr = memory.ReadPointer(details + AreaRowAt);
        if (rowPtr == 0) return null;

        var row = memory.Read<WorldAreaDatOffsets>(rowPtr);
        if (row.IdPtr == 0 || row.NamePtr == 0) return null;

        var id = memory.ReadUtf16(row.IdPtr, 128);
        var name = memory.ReadUtf16(row.NamePtr, 128);
        if (!IsValidText(id) || !IsValidText(name)) return null;
        if (row.Act is < 0 or > 20) return null;

        var act = row.Act;
        var isTown = row.IsTown;
        var hasWaypoint = row.HasWaypoint;
        var areaLevel = row.AreaLevel is > 0 and <= 200 ? row.AreaLevel : 0;
        var isMapArea = row.IsMapArea;
        var maxLevel = row.MaxLevel is > 0 and <= 200 ? row.MaxLevel : 0;
        var hash16 = row.Hash16;
        IReadOnlyList<string>? tags = null;
        if (RePoEData.TryGetWorldArea(id, out var repoe))
        {
            if (name.Length == 0 && repoe.Name.Length > 0) name = repoe.Name;
            if (areaLevel == 0) areaLevel = repoe.AreaLevel;
            tags = repoe.Tags;
        }

        return new WorldAreaInfo(id, name, act, isTown, hasWaypoint, areaLevel, tags, isMapArea, maxLevel, hash16);
    }

    private static bool IsValidText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var c in text)
        {
            if (char.IsControl(c)) return false;
        }
        return true;
    }
}
