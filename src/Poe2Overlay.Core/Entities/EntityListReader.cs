using System.Numerics;
using System.Runtime.InteropServices;
using GameOffsets.Natives;
using GameOffsets.Objects.Components;
using GameOffsets.Objects.States.InGameState;
using Poe2Overlay.Core.Game;
using Poe2Overlay.Core.Memory;

namespace Poe2Overlay.Core.Entities;

/// <summary>
/// Reads the area's awake entities into <see cref="EntitySnapshot"/>s. The entity map walk and component lookup come from
/// <see cref="GameReader"/>; the entity filter and the Render component layout come from GH2's GameOffsets structs.
/// Read-only.
/// </summary>
public sealed class EntityListReader
{
    // Offset of RenderOffsets.CurrentWorldPosition, taken from the GameOffsets struct instead of a number in offsets.json.
    private static readonly int RenderPositionOffset =
        (int)Marshal.OffsetOf<RenderOffsets>(nameof(RenderOffsets.CurrentWorldPosition));

    private static readonly int RenderTerrainHeightOffset =
        (int)Marshal.OffsetOf<RenderOffsets>(nameof(RenderOffsets.TerrainHeight));

    private readonly GameReader _game;
    private readonly MemoryReader _mem;

    public EntityListReader(GameReader game, MemoryReader mem)
    {
        _game = game;
        _mem = mem;
    }

    /// <summary>Awake entities, without the game's visual/decoration entities (ids from 0x40000000 up). Several reads per entity: not for every frame.</summary>
    public List<EntitySnapshot> ReadAwake(int maxEntities = 2000)
    {
        var result = new List<EntitySnapshot>();
        foreach (var (id, address) in _game.EnumerateEntities(sleeping: false, maxNodes: maxEntities))
        {
            if (!EntityFilter.IgnoreVisualsAndDecorations(new EntityNodeKey { id = id })) continue;

            var view = _game.ReadEntity(address);
            if (view is null) continue;

            Vector3? position = null;
            var terrainHeight = 0f;
            if (view.Components.TryGetValue("Render", out var render))
            {
                var p = _mem.Read<StdTuple3D<float>>(render + RenderPositionOffset);
                if (float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)) position = new Vector3(p.X, p.Y, p.Z);
                var h = _mem.Read<float>(render + RenderTerrainHeightOffset);
                if (float.IsFinite(h)) terrainHeight = h;
            }

            result.Add(new EntitySnapshot(address, view.Id, view.Path, view.IsValid, position, view.Components, terrainHeight));
        }
        return result;
    }
}
