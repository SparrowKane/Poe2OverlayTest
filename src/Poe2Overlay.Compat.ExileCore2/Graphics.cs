using System.Drawing;
using System.Numerics;
using CoreFontAlign = Poe2Overlay.Core.Api.FontAlign;
using CoreGraphics = Poe2Overlay.Core.Api.Graphics;

namespace ExileCore2;

/// <summary>
/// Thin ExileCore2-shaped shim forwarding all draw calls to <see cref="CoreGraphics"/>.
/// </summary>
public sealed class Graphics
{
    private readonly CoreGraphics _core;

    internal Graphics(CoreGraphics core) => _core = core;

    /// <summary>The underlying Poe2Overlay.Core Graphics instance.</summary>
    public CoreGraphics Core => _core;

    public bool SupportsImGui => _core.SupportsImGui;
    public Vector2 ScreenSize => _core.ScreenSize;

    public Vector2 MeasureText(string text) => _core.MeasureText(text);

    public void DrawText(string text, Vector2 position, Color color) => _core.DrawText(text, position, color);
    public void DrawText(string text, Vector2 position, uint argb = 0xFFFFFFFF) => _core.DrawText(text, position, argb);
    public void DrawText(string text, float x, float y, uint argb = 0xFFFFFFFF) => _core.DrawText(text, x, y, argb);
    public Vector2 DrawText(string text, Vector2 position, Color color, CoreFontAlign align) =>
        _core.DrawText(text, position, color, align);
    public Vector2 DrawText(string text, Vector2 position, CoreFontAlign align) =>
        _core.DrawText(text, position, Color.White, align);

    public Vector2 DrawTextWithBackground(
        string text, Vector2 position, Color color, Color backgroundColor,
        CoreFontAlign align = CoreFontAlign.Left, float paddingX = 4f, float paddingY = 2f) =>
        _core.DrawTextWithBackground(text, position, color, backgroundColor, align, paddingX, paddingY);

    public void DrawBox(RectangleF rect, Color color) => _core.DrawBox(rect, color);
    public void DrawBox(Vector2 topLeft, Vector2 bottomRight, Color color) => _core.DrawBox(topLeft, bottomRight, color);
    public void DrawBox(float x, float y, float w, float h, uint argb) => _core.DrawBox(x, y, w, h, argb);

    public void DrawFrame(RectangleF rect, Color color, int thickness = 1) => _core.DrawFrame(rect, color, thickness);
    public void DrawFrame(Vector2 topLeft, Vector2 bottomRight, Color color, int thickness = 1) =>
        _core.DrawFrame(topLeft, bottomRight, color, thickness);
    public void DrawFrame(float x, float y, float w, float h, uint argb, int thickness = 1) =>
        _core.DrawFrame(x, y, w, h, argb, thickness);

    public void DrawLine(Vector2 a, Vector2 b, float thickness, Color color) => _core.DrawLine(a, b, thickness, color);
    public void DrawLine(Vector2 a, Vector2 b, Color color, float thickness = 1f) => _core.DrawLine(a, b, thickness, color);
    public void DrawLine(float x1, float y1, float x2, float y2, uint argb, float thickness = 1f) =>
        _core.DrawLine(x1, y1, x2, y2, argb, thickness);

    public void DrawPoly(IReadOnlyList<Vector2> points, Color color, float thickness = 1f, bool closed = true) =>
        _core.DrawPoly(points, color, thickness, closed);

    public void DrawCircle(Vector2 center, float radius, Color color, float thickness = 1f, int segments = 32) =>
        _core.DrawCircle(center, radius, color, thickness, segments);

    public void DrawCircleFilled(Vector2 center, float radius, Color color, int segments = 32) =>
        _core.DrawCircleFilled(center, radius, color, segments);

    public void DrawCircleInWorld(
        Vector3 worldCenter, float radius, Color color, Func<Vector3, Vector2?> worldToScreen,
        float thickness = 1f, int segments = 32) =>
        _core.DrawCircleInWorld(worldCenter, radius, color, worldToScreen, thickness, segments);
}
