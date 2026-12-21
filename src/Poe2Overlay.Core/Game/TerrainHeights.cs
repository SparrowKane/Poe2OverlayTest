using GameOffsets.Objects.States.InGameState;
using Poe2Overlay.Core.Memory;

namespace Poe2Overlay.Core.Game;

/// <summary>
/// Ground height per grid cell, worked out on demand from the tile list (GH2's algorithm). Values are in the same
/// units as the Render component's TerrainHeight.
/// </summary>
public sealed class TerrainHeights
{
    private const int CellsPerTile = 23;
    private const float FinalMultiplier = 7.8125f;

    private readonly TileStructure[] _tiles;
    private readonly IReadOnlyDictionary<nint, sbyte[]> _subTiles;
    private readonly byte[] _selector, _rotator;
    private readonly int _tilesX;
    private readonly short _multiplier;

    public TerrainHeights(TileStructure[] tiles, IReadOnlyDictionary<nint, sbyte[]> subTiles,
        byte[] selector, byte[] rotator, int tilesX, short multiplier)
    {
        _tiles = tiles; _subTiles = subTiles; _selector = selector; _rotator = rotator;
        _tilesX = tilesX; _multiplier = multiplier;
    }

    public float At(int x, int y)
    {
        if (x < 0 || y < 0 || x / CellsPerTile >= _tilesX) return 0;
        var index = y / CellsPerTile * _tilesX + x / CellsPerTile;
        if (index >= _tiles.Length) return 0;
        var tile = _tiles[index];
        if (!_subTiles.TryGetValue(tile.SubTileDetailsPtr, out var heights)) return 0;

        int gx = x % CellsPerTile, gy = y % CellsPerTile;
        var rotation = tile.RotationSelector < _selector.Length ? Math.Min(_selector[tile.RotationSelector] * 3, 24) : 24;
        ReadOnlySpan<int> m = stackalloc int[] { CellsPerTile - gx - 1, gx, CellsPerTile - gy - 1, gy };
        int rx0 = _rotator[rotation], rx1 = _rotator[rotation + 1], ry0 = _rotator[rotation + 2];
        int ix = rx0 * 2 + rx1, iy = ry0 + (rx0 == 0 ? 2 : 0);
        var sub = ix < 4 && iy < 4 ? SubHeight(heights, m[ix], m[iy]) : 0;
        return (tile.TileHeight * (float)_multiplier + sub) * -FinalMultiplier;
    }

    // The array is either one value, one value per cell, or a small palette followed by 1, 2 or 4 bit indices.
    private static int SubHeight(sbyte[] data, int x, int y)
    {
        var i = y * CellsPerTile + x;
        return data.Length switch
        {
            0 => 0,
            1 => data[0],
            0x45 => Palette(data, (byte)data[(i >> 3) + 2] >> (i & 7) & 0x1),
            0x89 => Palette(data, (byte)data[(i >> 2) + 4] >> ((i & 3) << 1) & 0x3),
            0x119 => Palette(data, (byte)data[(i >> 1) + 16] >> ((i & 1) << 2) & 0xF),
            _ => i < data.Length ? data[i] : 0,
        };
    }

    private static int Palette(sbyte[] data, int index) => data[index];

    /// <summary>Reads the tile list and rotation tables; null (with the reason) when anything looks wrong.</summary>
    internal static TerrainHeights? Read(MemoryReader memory, GameReader game, in TerrainStruct terrain, out string status)
    {
        var selectorAt = game.StaticAddress("Terrain Rotation Selector");
        var rotatorAt = game.StaticAddress("Terrain Rotator Helper");
        if (selectorAt == 0 || rotatorAt == 0) { status = "rotation table signature not found"; return null; }
        var selector = memory.ReadBytes(selectorAt, 9);
        var rotator = memory.ReadBytes(rotatorAt, 27); // 25 used by the game; padded so index 24 + 2 is in range
        if (selector is null || rotator is null) { status = "could not read the rotation tables"; return null; }

        var count = (int)(terrain.TotalTiles.X * terrain.TotalTiles.Y);
        var tiles = memory.ReadArray<TileStructure>((nint)terrain.TileDetailsPtr.First, count);
        if (tiles.Length != count) { status = "could not read the tile list"; return null; }

        var subTiles = new Dictionary<nint, sbyte[]>();
        foreach (var tile in tiles)
        {
            var at = tile.SubTileDetailsPtr;
            if (at == 0 || subTiles.ContainsKey(at)) continue;
            var data = memory.ReadStdVector<sbyte>(at, 1024);
            if (data.Length <= 1024) subTiles[at] = data;
        }
        if (subTiles.Count == 0) { status = "no sub-tile height data"; return null; }

        status = "ok";
        return new TerrainHeights(tiles, subTiles, selector, rotator, (int)terrain.TotalTiles.X, terrain.TileHeightMultiplier);
    }
}
