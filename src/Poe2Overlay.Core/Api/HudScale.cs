using System.Numerics;
using Poe2Overlay.Core.Plugins;

namespace Poe2Overlay.Core.Api;

/// <summary>
/// Scales fixed panels with the game window. Panel settings are written for a reference size (windowed fullscreen);
/// position follows the window's width and height, and the panel's own size follows its height, like the game's UI.
/// Do not use it for drawings placed from game data (map, world positions), which already match the window.
/// </summary>
public static class HudScale
{
    public static bool Enabled { get; set; } = true;
    public static Vector2 Reference { get; set; }

    /// <summary>Set while the settings window scales with the game window.</summary>
    public static bool MenuEnabled { get; set; } = true;

    /// <summary>The size text is mostly drawn at, as a multiple of normal, so the Host can load a sharp font for it.</summary>
    public static float TextScale => Enabled || MenuEnabled ? WindowRatio(_window).Y : 1f;

    private static int _panels, _lastPanels;
    private static Vector2 _window;

    /// <summary>Starts a frame for the status line. Called before plugins draw.</summary>
    internal static void NewFrame(Vector2 window)
    {
        _lastPanels = Interlocked.Exchange(ref _panels, 0);
        _window = window;
    }

    internal static void CountPanel() => Interlocked.Increment(ref _panels);

    /// <summary>What is being scaled, for the Settings tab. No panels usually means the plugin DLLs are old.</summary>
    public static string Status =>
        $"Window {_window.X:0}x{_window.Y:0}, reference {Reference.X:0}x{Reference.Y:0}, " +
        (Enabled ? $"panel size x{Ratio(_window).Y:0.00}" : "panel scaling is OFF") + $", panels drawn: {_lastPanels}";

    /// <summary>Window size divided by reference size; (1, 1) while off or unknown.</summary>
    public static Vector2 Ratio(Vector2 window) =>
        Enabled ? WindowRatio(window) : Vector2.One;

    /// <summary>As <see cref="Ratio"/>, whether or not panel scaling is on.</summary>
    public static Vector2 WindowRatio(Vector2 window) =>
        Reference.X > 0 && Reference.Y > 0 && window.X > 0 && window.Y > 0 ? window / Reference : Vector2.One;
}

/// <summary>Draws one panel, given in reference pixels, onto the real canvas.</summary>
internal sealed class ScaledCanvas : IOverlayCanvas
{
    private readonly IOverlayCanvas _inner;
    private readonly Vector2 _origin, _target, _ratio;
    private readonly float _scale;

    /// <summary>A panel: its origin moves with the window and it is resized around that origin.</summary>
    public static ScaledCanvas Panel(IOverlayCanvas inner, Vector2 origin)
    {
        HudScale.CountPanel();
        return new ScaledCanvas(inner, origin, origin * HudScale.Ratio(inner.ScreenSize));
    }

    /// <summary>Something placed from game data: the anchor stays and only the size around it changes.</summary>
    public static ScaledCanvas Around(IOverlayCanvas inner, Vector2 anchor) => new(inner, anchor, anchor);

    private ScaledCanvas(IOverlayCanvas inner, Vector2 origin, Vector2 target)
    {
        _inner = inner;
        _ratio = HudScale.Ratio(inner.ScreenSize);
        _scale = _ratio.Y;
        _origin = origin;
        _target = target;
    }

    public float Scale => _scale;

    public Vector2 Map(float x, float y) => _target + (new Vector2(x, y) - _origin) * _scale;

    public void Text(float x, float y, string text, uint colorArgb = 0xFFFFFFFF)
    {
        var p = Map(x, y);
        _inner.TextScaled(p.X, p.Y, text, colorArgb, _scale);
    }

    public void Rect(float x, float y, float w, float h, uint colorArgb, bool filled = false)
    {
        var p = Map(x, y);
        _inner.Rect(p.X, p.Y, w * _scale, h * _scale, colorArgb, filled);
    }

    public void Line(float x1, float y1, float x2, float y2, uint colorArgb, float thickness = 1f)
    {
        Vector2 a = Map(x1, y1), b = Map(x2, y2);
        _inner.Line(a.X, a.Y, b.X, b.Y, colorArgb, thickness * _scale);
    }

    // The ImGui overlay measures at the scaled size, so convert back to the panel's own units.
    public Vector2 MeasureText(string text) =>
        _inner.SupportsImGui ? _inner.MeasureText(text) / _scale : _inner.MeasureText(text);
    public Vector2 ScreenSize => _inner.ScreenSize / _ratio;
    public bool SupportsImGui => _inner.SupportsImGui;
}
