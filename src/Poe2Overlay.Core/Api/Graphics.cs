using System.Drawing;
using System.Numerics;
using ImGuiNET;
using Poe2Overlay.Core.Plugins;

namespace Poe2Overlay.Core.Api;

/// <summary>Text alignment flags matching ExileCore's FontAlign.</summary>
[Flags]
public enum FontAlign
{
    Left = 0,
    Center = 1,
    Right = 2,
    Top = 0,
    VerticalCenter = 4,
    Bottom = 8,
}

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
    private static uint ToImGuiAbgr(Color c) => ((uint)c.A << 24) | ((uint)c.B << 16) | ((uint)c.G << 8) | c.R;

    public Vector2 MeasureText(string text) => Raw.MeasureText(text);

    /// <summary>
    /// Scales what is drawn until disposed, as one panel whose top-left setting is <paramref name="origin"/>. See
    /// <see cref="HudScale"/>.
    /// </summary>
    public IDisposable Hud(Vector2 origin)
    {
        var previous = Raw;
        Canvas = ScaledCanvas.Panel(previous, origin);
        return new Restore(this, previous);
    }

    /// <summary>
    /// Scales the size of what is drawn around <paramref name="anchor"/> until disposed, without moving the anchor.
    /// For labels, bars and markers placed from game data.
    /// </summary>
    public IDisposable At(Vector2 anchor)
    {
        var previous = Raw;
        Canvas = ScaledCanvas.Around(previous, anchor);
        return new Restore(this, previous);
    }

    private sealed class Restore(Graphics graphics, IOverlayCanvas previous) : IDisposable
    {
        public void Dispose() => graphics.Canvas = previous;
    }

    public void DrawText(string text, Vector2 position, Color color) => Raw.Text(position.X, position.Y, text, ToArgb(color));
    public void DrawText(string text, Vector2 position, uint argb = 0xFFFFFFFF) => Raw.Text(position.X, position.Y, text, argb);
    public void DrawText(string text, float x, float y, uint argb = 0xFFFFFFFF) => Raw.Text(x, y, text, argb);

    public Vector2 DrawText(string text, Vector2 position, Color color, FontAlign align)
    {
        var size = MeasureText(text);
        var pos = AlignPosition(position, size, align);
        Raw.Text(pos.X, pos.Y, text, ToArgb(color));
        return size;
    }

    public Vector2 DrawTextWithBackground(
        string text, Vector2 position, Color color, Color backgroundColor,
        FontAlign align = FontAlign.Left, float paddingX = 4f, float paddingY = 2f)
    {
        var size = MeasureText(text);
        var pos = AlignPosition(position, size, align);
        Raw.Rect(pos.X - paddingX, pos.Y - paddingY, size.X + paddingX * 2f, size.Y + paddingY * 2f, ToArgb(backgroundColor), filled: true);
        Raw.Text(pos.X, pos.Y, text, ToArgb(color));
        return size;
    }

    /// <summary>Filled rectangle.</summary>
    public void DrawBox(RectangleF rect, Color color) => Raw.Rect(rect.X, rect.Y, rect.Width, rect.Height, ToArgb(color), filled: true);
    public void DrawBox(Vector2 topLeft, Vector2 bottomRight, Color color) =>
        Raw.Rect(topLeft.X, topLeft.Y, bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y, ToArgb(color), filled: true);
    public void DrawBox(float x, float y, float w, float h, uint argb) => Raw.Rect(x, y, w, h, argb, filled: true);

    /// <summary>Rectangle outline; thicknesses above 1 are drawn as nested 1px outlines growing inward.</summary>
    public void DrawFrame(RectangleF rect, Color color, int thickness = 1) => DrawFrame(rect.X, rect.Y, rect.Width, rect.Height, ToArgb(color), thickness);
    public void DrawFrame(Vector2 topLeft, Vector2 bottomRight, Color color, int thickness = 1) =>
        DrawFrame(topLeft.X, topLeft.Y, bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y, ToArgb(color), thickness);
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

    public void DrawPoly(IReadOnlyList<Vector2> points, Color color, float thickness = 1f, bool closed = true)
    {
        if (points.Count < 2) return;
        var argb = ToArgb(color);
        for (var i = 1; i < points.Count; i++)
            Raw.Line(points[i - 1].X, points[i - 1].Y, points[i].X, points[i].Y, argb, thickness);
        if (closed && points.Count > 2)
            Raw.Line(points[^1].X, points[^1].Y, points[0].X, points[0].Y, argb, thickness);
    }

    public void DrawCircle(Vector2 center, float radius, Color color, float thickness = 1f, int segments = 32)
    {
        if (radius <= 0f || segments < 3) return;
        if (SupportsImGui)
        {
            var (c, scale) = Placed(center);
            ImGui.GetBackgroundDrawList().AddCircle(c, radius * scale, ToImGuiAbgr(color), segments, thickness * scale);
            return;
        }

        var argb = ToArgb(color);
        var step = MathF.Tau / segments;
        var prev = new Vector2(center.X + radius, center.Y);
        for (var i = 1; i <= segments; i++)
        {
            var angle = i * step;
            var next = new Vector2(center.X + MathF.Cos(angle) * radius, center.Y + MathF.Sin(angle) * radius);
            Raw.Line(prev.X, prev.Y, next.X, next.Y, argb, thickness);
            prev = next;
        }
    }

    public void DrawCircleFilled(Vector2 center, float radius, Color color, int segments = 32)
    {
        if (radius <= 0f || segments < 3) return;
        if (SupportsImGui)
        {
            var (c, scale) = Placed(center);
            ImGui.GetBackgroundDrawList().AddCircleFilled(c, radius * scale, ToImGuiAbgr(color), segments);
            return;
        }

        // GDI fallback: approximate with horizontal fill spans.
        var argb = ToArgb(color);
        var rInt = (int)MathF.Ceiling(radius);
        for (var dy = -rInt; dy <= rInt; dy++)
        {
            var inside = radius * radius - dy * dy;
            if (inside <= 0f) continue;
            var halfW = MathF.Sqrt(inside);
            Raw.Rect(center.X - halfW, center.Y + dy, halfW * 2f, 1f, argb, filled: true);
        }
    }

    /// <summary>
    /// Draws a horizontal circle in world space (X/Y plane at <paramref name="worldCenter"/>.Z) using the supplied
    /// <paramref name="worldToScreen"/> projector (typically <c>GameController.WorldToScreen</c>).
    /// </summary>
    public void DrawCircleInWorld(
        Vector3 worldCenter, float radius, Color color, Func<Vector3, Vector2?> worldToScreen,
        float thickness = 1f, int segments = 32)
    {
        if (radius <= 0f || segments < 3) return;
        var argb = ToArgb(color);
        var step = MathF.Tau / segments;
        Vector2? first = null;
        Vector2? prev = null;

        for (var i = 0; i < segments; i++)
        {
            var angle = i * step;
            var worldPoint = new Vector3(
                worldCenter.X + MathF.Cos(angle) * radius,
                worldCenter.Y + MathF.Sin(angle) * radius,
                worldCenter.Z);
            var screenPoint = worldToScreen(worldPoint);
            if (i == 0) first = screenPoint;
            if (prev is { } a && screenPoint is { } b)
                Raw.Line(a.X, a.Y, b.X, b.Y, argb, thickness);
            prev = screenPoint;
        }

        if (prev is { } last && first is { } start)
            Raw.Line(last.X, last.Y, start.X, start.Y, argb, thickness);
    }

    // Circles go straight to ImGui, so they apply the panel's scaling themselves.
    private (Vector2 Point, float Scale) Placed(Vector2 point) =>
        Raw is ScaledCanvas scaled ? (scaled.Map(point.X, point.Y), scaled.Scale) : (point, 1f);

    private static Vector2 AlignPosition(Vector2 position, Vector2 size, FontAlign align)
    {
        var x = position.X;
        var y = position.Y;
        if (align.HasFlag(FontAlign.Center)) x -= size.X * 0.5f;
        else if (align.HasFlag(FontAlign.Right)) x -= size.X;

        if (align.HasFlag(FontAlign.VerticalCenter)) y -= size.Y * 0.5f;
        else if (align.HasFlag(FontAlign.Bottom)) y -= size.Y;

        return new Vector2(x, y);
    }
}
