using System.Numerics;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Game;
using Poe2Overlay.Core.Memory;
using Poe2Overlay.Core.Offsets;

namespace Poe2Overlay.Core.Plugins;

/// <summary>Read-only context handed to plugins. There is deliberately no input API.</summary>
public sealed class PluginContext
{
    public required MemoryReader Memory { get; init; }
    public required OffsetStore Offsets { get; init; }
    public required PlayerTracker Player { get; init; }
    public required GameReader Game { get; init; }
    public required string DataDirectory { get; init; }
    public required Action<string> Log { get; init; }

    /// <summary>ExileCore-style facade. Not required, so contexts built by older Hosts still compile; BaseSettingsPlugin needs it.</summary>
    public GameController? Controller { get; init; }
}

/// <summary>Collects draw commands; the Host decides how to render them.</summary>
public interface IOverlayCanvas
{
    void Text(float x, float y, string text, uint colorArgb = 0xFFFFFFFF);
    void Rect(float x, float y, float w, float h, uint colorArgb, bool filled = false);
    void Line(float x1, float y1, float x2, float y2, uint colorArgb, float thickness = 1f);

    /// <summary>
    /// Size of the text as it would be drawn. Default interface member, so plugins built before this existed still load;
    /// the GDI fallback window uses this rough estimate, the ImGui overlay measures for real.
    /// </summary>
    Vector2 MeasureText(string text) => new(text.Length * 7f, 16f);

    /// <summary>Size of the overlay in pixels. Default interface member, like MeasureText.</summary>
    Vector2 ScreenSize => new(1920f, 1080f);

    /// <summary>True when ImGui.* calls made during Render() are drawn (the ImGui overlay; false for the GDI window).</summary>
    bool SupportsImGui => false;
}

public interface IPlugin
{
    string Name { get; }
    void Initialize(PluginContext context);
    /// <summary>Called ~every tick. Read state here.</summary>
    void Tick();
    /// <summary>Called every frame. Draw here.</summary>
    void Render(IOverlayCanvas canvas);
    void Shutdown();
}
