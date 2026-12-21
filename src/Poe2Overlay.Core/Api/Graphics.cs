using System.Drawing;
using System.Numerics;
using Poe2Overlay.Core.Plugins;

namespace Poe2Overlay.Core.Api;

/// <summary>
/// ExileCore-style drawing object. It forwards to the canvas of the current frame, so it works with both overlay
/// windows. Plugins that want more can call ImGui.* directly while <see cref="SupportsImGui"/> is true; ImGui draw
/// calls made during Render go to the background draw list's frame.
/// </summary>
public sealed class Graphics
{
    internal IOverlayCanvas? Canvas { get; set; }

    public IOverlayCanvas Raw => Canvas ?? throw new InvalidOperationException("Graphics can only be used inside Render().");
    public bool SupportsImGui => Canvas?.SupportsImGui ?? false;
    public Vector2 ScreenSize => Raw.ScreenSize;

    public static uint ToArgb(Color c) => unchecked((uint)c.ToArgb());

    public Vector2 MeasureText(string text) => Raw.MeasureText(text);

    public void DrawText(string text, Vector2 position, Color color) => Raw.Text(position.X, position.Y, text, ToArgb(color));
    public void DrawText(string text, Vector2 position, uint argb = 0xFFFFFFFF) => Raw.Text(position.X, position.Y, text, argb);
    public void DrawText(string text, float x, float y, uint argb = 0xFFFFFFFF) => Raw.Text(x, y, text, argb);

    /// <summary>Filled rectangle.</summary>
    public void DrawBox(RectangleF rect, Color color) => Raw.Rect(rect.X, rect.Y, rect.Width, rect.Height, ToArgb(color), filled: true);
    public void DrawBox(float x, float y, float w, float h, uint argb) => Raw.Rect(x, y, w, h, argb, filled: true);

    /// <summary>Rectangle outline; thicknesses above 1 are drawn as nested 1px outlines growing inward.</summary>
    public void DrawFrame(RectangleF rect, Color color, int thickness = 1) => DrawFrame(rect.X, rect.Y, rect.Width, rect.Height, ToArgb(color), thickness);
    public void DrawFrame(float x, float y, float w, float h, uint argb, int thickness = 1)
    {
        for (var i = 0; i < Math.Max(1, thickness); i++)
        {
            var w2 = w - 2 * i; var h2 = h - 2 * i;
            if (w2 <= 0 || h2 <= 0) break;
            Raw.Rect(x + i, y + i, w2, h2, argb);
        }
    }

    public void DrawLine(Vector2 a, Vector2 b, float thickness, Color color) => Raw.Line(a.X, a.Y, b.X, b.Y, ToArgb(color), thickness);
    public void DrawLine(float x1, float y1, float x2, float y2, uint argb, float thickness = 1f) => Raw.Line(x1, y1, x2, y2, argb, thickness);
}
