using Poe2Overlay.Core.Game;
using Poe2Overlay.Core.Plugins;

namespace SamplePlugin;

/// <summary>
/// Read-only status panel: character name and level, life / mana / energy shield bars,
/// the current area level and hash, and how many entities the game has loaded.
/// </summary>
public sealed class SamplePlugin : IPlugin
{
    private sealed record Snapshot(AreaSummary? Area, int Awake, int Sleeping);

    private PluginContext? _ctx;
    private volatile Snapshot? _snapshot;
    private long _nextReadAt;

    public string Name => "Status panel";
    public void Initialize(PluginContext context) => _ctx = context;
    public void Shutdown() { }

    /// <summary>Runs on the tick thread. Area data changes slowly, so it is read a few times per second.</summary>
    public void Tick()
    {
        if (_ctx is null) return;
        var now = Environment.TickCount64;
        if (now < _nextReadAt) return;
        _nextReadAt = now + 250;

        try
        {
            var area = _ctx.Game.ReadAreaSummary();
            var (awake, sleeping) = area is null ? (0, 0) : _ctx.Game.ReadEntityCounts();
            _snapshot = new Snapshot(area, awake, sleeping);
        }
        catch
        {
            // Keep showing the previous snapshot if one read fails.
        }
    }

    /// <summary>Runs on the UI thread every frame. Only draws; it never reads game memory.</summary>
    public void Render(IOverlayCanvas canvas)
    {
        var tracker = _ctx?.Player;
        if (tracker is null) return;

        const float x = 20f;
        var y = 20f;

        var p = tracker.Current;
        if (p is null)
        {
            canvas.Text(x, y, $"Waiting: {tracker.Status}", 0xFFFFC800);
            return;
        }

        var who = string.IsNullOrEmpty(p.Name) ? "Player" : p.Name;
        canvas.Text(x, y, $"{who}   level {p.Level}", 0xFFFFFFFF);
        y += 26;

        y = DrawVital(canvas, x, y, "Life", p.LifeCurrent, p.LifeMax, 0xFFFF6060, 0xFFC02828);
        if (p.ManaMax > 0)
            y = DrawVital(canvas, x, y, "Mana", p.ManaCurrent, p.ManaMax, 0xFF6090FF, 0xFF2848C0);
        if (p.EsMax > 0)
            y = DrawVital(canvas, x, y, "Energy shield", p.EsCurrent, p.EsMax, 0xFF80E0FF, 0xFF3898B8);

        var snap = _snapshot;
        if (snap?.Area is { } area)
        {
            canvas.Text(x, y, $"Area level {area.Level}   hash 0x{area.Hash:X}", 0xFFCCCCCC);
            y += 20;
            canvas.Text(x, y, $"Entities: {snap.Awake} awake, {snap.Sleeping} sleeping", 0xFFCCCCCC);
        }
    }

    /// <summary>Draws a labelled bar and returns the Y position for whatever comes next.</summary>
    private static float DrawVital(IOverlayCanvas canvas, float x, float y, string label,
        int current, int max, uint textColor, uint barColor)
    {
        const float width = 200f, height = 12f;

        canvas.Text(x, y, $"{label} {current}/{max}", textColor);
        var barY = y + 22;

        canvas.Rect(x, barY, width, height, 0xFF202020, filled: true);
        if (max > 0)
        {
            var fraction = Math.Clamp(current / (float)max, 0f, 1f);
            canvas.Rect(x, barY, width * fraction, height, barColor, filled: true);
        }
        canvas.Rect(x, barY, width, height, 0xFFFFFFFF);

        return barY + height + 10;
    }
}
