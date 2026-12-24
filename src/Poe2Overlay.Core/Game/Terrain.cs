using System.Numerics;
using GameOffsets.Objects.States.InGameState;
using Poe2Overlay.Core.Memory;

namespace Poe2Overlay.Core.Game;

/// <summary>
/// The current area's walkable grid, copied once per area. Two cells are packed in each byte (even X in the low
/// four bits); a value of 0 is blocked, anything else is walkable (GH2's reading of the data).
/// </summary>
public sealed class TerrainData
{
    /// <summary>World units per grid cell.</summary>
    public const float WorldToGrid = 250f / 23f;

    private int[][]? _rows;
    private float[][]? _heightRows;

    public TerrainData(byte[] walkable, int bytesPerRow, TerrainHeights? heights = null, string heightStatus = "not read")
    {
        Heights = heights;
        HeightStatus = heightStatus;
        GridWalkableData = walkable;
        BytesPerRow = bytesPerRow;
    }

    /// <summary>Centre of every tile (grid units), by the path of the tile's file.</summary>
    public IReadOnlyDictionary<string, List<Vector2>> Tiles { get; init; } = new Dictionary<string, List<Vector2>>();

    // GH2's names.
    public byte[] GridWalkableData { get; }
    public int BytesPerRow { get; }

    public int Width => BytesPerRow * 2;
    public int Height => GridWalkableData.Length / BytesPerRow;

    /// <summary>Raw value of a cell (0-15); 0 outside the grid.</summary>
    public int Value(int x, int y)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height) return 0;
        return (GridWalkableData[y * BytesPerRow + x / 2] >> ((x & 1) * 4)) & 0xF;
    }

    public bool IsWalkable(int x, int y) => Value(x, y) != 0;

    public TerrainHeights? Heights { get; }
    public string HeightStatus { get; }

    /// <summary>Ground height of a cell; 0 when heights could not be read.</summary>
    public float HeightAt(int x, int y) => Heights?.At(x, y) ?? 0;

    /// <summary>GH2's shape, [y][x]. Built on first use; large on big maps.</summary>
    public float[][] GridHeightData => _heightRows ??= Enumerable.Range(0, Height)
        .Select(y => Enumerable.Range(0, Width).Select(x => HeightAt(x, y)).ToArray()).ToArray();

    /// <summary>
    /// The boundary between walkable and blocked cells as line segments in grid units, with straight runs merged.
    /// Scans the whole grid: call once per area and keep the result.
    /// </summary>
    public List<(Vector2 A, Vector2 B)> BuildWalls(int maxRun = int.MaxValue)
    {
        var walls = new List<(Vector2, Vector2)>();
        Scan(Height, Width, (line, i) => IsWalkable(i, line - 1) != IsWalkable(i, line),
            (line, from, to) => walls.Add((new(from, line), new(to, line))));
        Scan(Width, Height, (line, i) => IsWalkable(line - 1, i) != IsWalkable(line, i),
            (line, from, to) => walls.Add((new(line, from), new(line, to))));
        return walls;

        void Scan(int lines, int length, Func<int, int, bool> edge, Action<int, int, int> add)
        {
            for (var line = 0; line <= lines; line++)
            for (int i = 0, start = -1; i <= length; i++)
            {
                var on = i < length && edge(line, i);
                if (start >= 0 && (!on || i - start >= maxRun)) { add(line, start, i); start = -1; }
                if (on && start < 0) start = i;
            }
        }
    }

    /// <summary>ExileCore's shape of the same data, [y][x]. Built on first use; large on big maps.</summary>
    public int[][] RawPathfindingData => _rows ??= Enumerable.Range(0, Height)
        .Select(y => Enumerable.Range(0, Width).Select(x => Value(x, y)).ToArray()).ToArray();

    public static Vector2 ToGrid(Vector3 world) => new(world.X / WorldToGrid, world.Y / WorldToGrid);

    /// <summary>World position of a cell's centre at the given height.</summary>
    public static Vector3 ToWorld(int x, int y, float height) =>
        new((x + 0.5f) * WorldToGrid, (y + 0.5f) * WorldToGrid, height);
}

/// <summary>Reads <see cref="TerrainData"/> through GH2's TerrainStruct, rejecting implausible values.</summary>
internal static class TerrainReader
{
    private const long MaxCells = 100_000_000;
    private const int TileSize = 0x38; // bytes per TileStructure

    private static readonly int TerrainAt =
        Layout.Off<AreaInstanceOffsets>(nameof(AreaInstanceOffsets.TerrainMetadata), 0x940);

    public static TerrainData? Read(MemoryReader memory, GameReader game, nint areaInstance, out string status)
    {
        var t = memory.Read<TerrainStruct>(areaInstance + TerrainAt);
        long tilesX = t.TotalTiles.X, tilesY = t.TotalTiles.Y;
        const int cellsPerTile = 23;

        if (tilesX is <= 0 or > 1000 || tilesY is <= 0 or > 1000 || tilesX * tilesY * cellsPerTile * cellsPerTile > MaxCells)
        { status = $"implausible tile count {tilesX} x {tilesY} (TerrainMetadata offset stale?)"; return null; }

        var tileBytes = (long)t.TileDetailsPtr.Last - (long)t.TileDetailsPtr.First;
        if (tileBytes != tilesX * tilesY * TileSize)
        { status = $"tile list is {tileBytes} bytes, expected {tilesX * tilesY * TileSize}"; return null; }

        var length = (long)t.GridWalkableData.Last - (long)t.GridWalkableData.First;
        var bytesPerRow = t.BytesPerRow;
        if (bytesPerRow < (tilesX * cellsPerTile + 1) / 2 || bytesPerRow > 20_000 ||
            length < bytesPerRow * tilesY * cellsPerTile || length > MaxCells || length % bytesPerRow != 0)
        { status = $"walkable data looks wrong: {length} bytes, {bytesPerRow} per row, {tilesX} x {tilesY} tiles"; return null; }

        var data = memory.ReadBytes((nint)t.GridWalkableData.First, (int)length);
        if (data is null) { status = "could not read the walkable data"; return null; }
        var heights = TerrainHeights.Read(memory, game, t, out var heightStatus);
        status = "ok";
        return new TerrainData(data, bytesPerRow, heights, heightStatus)
        { Tiles = ReadTiles(memory, (nint)t.TileDetailsPtr.First, (int)tilesX, (int)tilesY) };
    }

    private static Dictionary<string, List<Vector2>> ReadTiles(MemoryReader memory, nint first, int tilesX, int tilesY)
    {
        var tiles = new Dictionary<string, List<Vector2>>();
        var raw = memory.ReadBytes(first, tilesX * tilesY * TileSize);
        if (raw is null) return tiles;
        var names = new Dictionary<nint, string>(); // many tiles share a file
        for (var i = 0; i < tilesX * tilesY; i++)
        {
            var file = (nint)BitConverter.ToInt64(raw, i * TileSize + 8); // TileStructure.TgtFilePtr
            if (file == 0) continue;
            if (!names.TryGetValue(file, out var name)) names[file] = name = memory.ReadStdWString(file + 8); // TgtPath
            if (name.Length == 0) continue;
            if (!tiles.TryGetValue(name, out var cells)) tiles[name] = cells = new();
            cells.Add(new((i % tilesX + 0.5f) * 23, (i / tilesX + 0.5f) * 23));
        }
        return tiles;
    }
}
