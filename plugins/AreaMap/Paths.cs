using System.Numerics;
using Poe2Overlay.Core.Game;

namespace AreaMap;

/// <summary>
/// Shortest walkable routes from one place to several, found in a single search (Dijkstra with a ring of buckets;
/// a straight step costs 10, a diagonal 14). Buffers are reused, so run one search at a time.
/// </summary>
internal sealed class PathFinder
{
    private static readonly (int X, int Y)[] Steps =
        { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, 1), (1, -1), (-1, -1) };

    private int[] _cost = Array.Empty<int>();
    private byte[] _came = Array.Empty<byte>(); // index into Steps

    public Vector2[][] Find(TerrainData t, Vector2 from, Vector2[] goals)
    {
        int width = t.Width, size = width * t.Height;
        if (_cost.Length != size) { _cost = new int[size]; _came = new byte[size]; }
        Array.Fill(_cost, int.MaxValue);

        var start = Nearest(t, from);
        if (start < 0) return goals.Select(_ => Array.Empty<Vector2>()).ToArray();
        var ends = goals.Select(g => Nearest(t, g)).ToArray(); // one per goal, -1 where there is no walkable cell
        var wanted = new HashSet<int>(ends.Where(c => c >= 0));

        var buckets = Enumerable.Range(0, 15).Select(_ => new List<int>()).ToArray();
        _cost[start] = 0;
        buckets[0].Add(start);
        for (int cost = 0, pending = 1; pending > 0 && wanted.Count > 0; cost++)
        {
            var bucket = buckets[cost % 15];
            foreach (var cell in bucket)
            {
                pending--;
                if (_cost[cell] != cost) continue; // reached more cheaply since
                wanted.Remove(cell);
                int x = cell % width, y = cell / width;
                for (var i = 0; i < Steps.Length; i++)
                {
                    var (dx, dy) = Steps[i];
                    if (!t.IsWalkable(x + dx, y + dy)) continue;
                    var diagonal = dx != 0 && dy != 0;
                    if (diagonal && (!t.IsWalkable(x + dx, y) || !t.IsWalkable(x, y + dy))) continue; // no corner cutting
                    var next = cell + dy * width + dx;
                    var total = cost + (diagonal ? 14 : 10);
                    if (total >= _cost[next]) continue;
                    _cost[next] = total;
                    _came[next] = (byte)i;
                    buckets[total % 15].Add(next);
                    pending++;
                }
            }
            bucket.Clear();
        }

        // In the order of the goals; empty for one that cannot be reached.
        return ends.Select(end => end >= 0 && _cost[end] != int.MaxValue ? Trace(width, start, end) : Array.Empty<Vector2>()).ToArray();
    }

    // From start to end, keeping every fourth cell.
    private Vector2[] Trace(int width, int start, int end)
    {
        var points = new List<Vector2>();
        for (int cell = end, n = 0; ; n++)
        {
            if (n % 4 == 0 || cell == start) points.Add(new(cell % width + 0.5f, cell / width + 0.5f));
            if (cell == start) break;
            var (dx, dy) = Steps[_came[cell]];
            cell -= dy * width + dx;
        }
        points.Reverse();
        return points.ToArray();
    }

    // The walkable cell at or closest to a point (a tile's centre can be inside a wall), or -1.
    private static int Nearest(TerrainData t, Vector2 grid)
    {
        int cx = (int)grid.X, cy = (int)grid.Y;
        for (var r = 0; r <= 30; r++)
        for (var dy = -r; dy <= r; dy++)
        for (var dx = -r; dx <= r; dx++)
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == r && t.IsWalkable(cx + dx, cy + dy))
                return (cy + dy) * t.Width + cx + dx;
        return -1;
    }
}
