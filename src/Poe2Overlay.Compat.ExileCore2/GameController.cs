using System.Numerics;
using ExileCore2.PoEMemory;
using ExileCore2.PoEMemory.MemoryObjects;
using Poe2Overlay.Core.Game;
using Poe2Overlay.Core.Memory;
using Poe2Overlay.Core.Offsets;
using CoreGameController = Poe2Overlay.Core.Api.GameController;

namespace ExileCore2;

/// <summary>
/// ExileCore2-shaped GameController facade backed by <see cref="CoreGameController"/>.
/// Exposes <see cref="Game"/>, <see cref="IngameState"/>, <see cref="Data"/>, <see cref="Camera"/>,
/// <see cref="EntityListWrapper"/>, <see cref="Area"/>, and <see cref="Player"/> while keeping
/// <see cref="Core"/> accessible for Poe2Overlay-native APIs.
/// </summary>
public sealed class GameController
{
    internal GameController(CoreGameController core)
    {
        Core = core;
        Game = new TheGame(core);
        EntityListWrapper = new EntityListWrapper(core);
        Area = new AreaController(core);
    }

    /// <summary>The underlying Poe2Overlay.Core GameController.</summary>
    public CoreGameController Core { get; }

    public TheGame Game { get; }
    public IngameState IngameState => Game.IngameState;
    public IngameData Data => Game.IngameState.Data;
    public Camera Camera => Game.IngameState.Camera;
    public EntityListWrapper EntityListWrapper { get; }
    public AreaController Area { get; }

    public Entity? Player => Core.Player is { } p ? Entity.From(p) : null;
    public bool InGame => Core.IsInGame;
    public bool IsInGame => Core.IsInGame;
    public int AreaChangeCount => Core.AreaChangeCount;
    public Vector2 ScreenSize => Core.ScreenSize;
    public Vector2? WorldToScreen(Vector3 world) => Core.WorldToScreen(world);

    public TerrainData? Terrain => Core.Terrain;
    public LargeMapView? LargeMap => Core.LargeMap;

    public GameReader Reader => Core.Reader;
    public MemoryReader Memory => Core.Memory;
    public OffsetStore Offsets => Core.Offsets;
    public string DataDirectory => Core.DataDirectory;
    public string Status => Core.Status;
    public void Log(string message) => Core.Log(message);
}
