using System.Numerics;

namespace Poe2Overlay.Core.Game;

/// <summary>
/// The open large map: where the character sits on screen and how grid cells map to pixels. The projection and its
/// constants (38.7 degree angle, 0.187812 zoom baseline, small centre bias) are those of GH2's Radar plugin.
/// </summary>
/// <param name="Position">The map element's centre before panning.</param>
public sealed record LargeMapView(Vector2 Position, Vector2 Shift, Vector2 DefaultShift, float Zoom, float ScreenHeight)
{
    private const double CameraAngle = 38.7 * Math.PI / 180;

    public Vector2 Center => Position + Shift + DefaultShift + new Vector2(0.6f, 0.3f);

    /// <summary>Pixel length of one grid unit along the two projection axes.</summary>
    public Vector2 CellScale(float multiplier = 1f)
    {
        var diagonal = Math.Sqrt(2560.0 * 2560 + 1600.0 * 1600) * ScreenHeight / 1600;
        var k = diagonal * Zoom * 0.187812 * multiplier / 240;
        return new Vector2((float)(k * Math.Cos(CameraAngle)), (float)(k * Math.Sin(CameraAngle)));
    }

    /// <summary>Screen offset from <see cref="Center"/> for a grid offset and height difference from the character.</summary>
    public static Vector2 Project(Vector2 gridDelta, Vector2 cellScale, float heightDelta = 0) =>
        new((gridDelta.X - gridDelta.Y) * cellScale.X,
            (heightDelta / TerrainData.WorldToGrid - (gridDelta.X + gridDelta.Y)) * cellScale.Y);
}
