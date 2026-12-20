using Poe2Overlay.Core.Plugins;

namespace SamplePlugin;

/// <summary>Read-only overlay plugin: draws the local player's life and mana as text and bars.</summary>
public sealed class SamplePlugin : IPlugin
{
    private PluginContext? _ctx;

    public string Name => "Life and mana readout";
    public void Initialize(PluginContext context) => _ctx = context;
    public void Tick() { }
    public void Shutdown() { }

    public void Render(IOverlayCanvas canvas)
    {
        var tracker = _ctx?.Player;
        if (tracker is null) return;

        var p = tracker.Current;
        if (p is null)
        {
            canvas.Text(20, 20, tracker.IsScanning ? "Looking for your character..." : "Character not found", 0xFFFFC800);
            return;
        }

        canvas.Text(20, 20, $"Life {p.LifeCurrent}/{p.LifeMax}", 0xFFFF6060);
        DrawBar(canvas, 20, 42, p.LifeCurrent, p.LifeMax, 0xFFC02828);

        if (p.ManaMax >= 0)
        {
            canvas.Text(20, 64, $"Mana {p.ManaCurrent}/{p.ManaMax}", 0xFF6090FF);
            DrawBar(canvas, 20, 86, p.ManaCurrent, p.ManaMax, 0xFF2848C0);
        }
    }

    private static void DrawBar(IOverlayCanvas canvas, float x, float y, int current, int max, uint color)
    {
        const float width = 200f, height = 12f;
        canvas.Rect(x, y, width, height, 0xFF202020, filled: true);
        if (max > 0)
        {
            var fraction = Math.Clamp(current / (float)max, 0f, 1f);
            canvas.Rect(x, y, width * fraction, height, color, filled: true);
        }
        canvas.Rect(x, y, width, height, 0xFFFFFFFF);
    }
}
