using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Game;

namespace SamplePlugin;

public sealed class SamplePluginSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(false);

    [Menu("Show area info", "Display area name, level, hash, and entity counts.")]
    public ToggleNode ShowAreaInfo { get; set; } = new(true);

    [Menu("Panel X", "Horizontal position in pixels.")]
    public RangeNode<int> X { get; set; } = new(20, 0, 3840);

    [Menu("Panel Y", "Vertical position in pixels.")]
    public RangeNode<int> Y { get; set; } = new(20, 0, 2160);

    [Menu("Bar width", "Width of the vital bars in pixels.")]
    public RangeNode<int> BarWidth { get; set; } = new(200, 50, 600);
}

/// <summary>
/// Read-only status panel: character name and level, life / mana / energy shield bars,
/// the current area name, level and hash, and how many entities the game has loaded.
/// </summary>
public sealed class SamplePlugin : BaseSettingsPlugin<SamplePluginSettings>
{
    private sealed record Snapshot(AreaSummary? Area, string AreaName, int Awake, int Sleeping);

    private volatile Snapshot? _snapshot;
    private long _nextReadAt;

    public override string PluginName => "Status panel";

    /// <summary>Runs on the tick thread. Area data changes slowly, so it is read a few times per second.</summary>
    public override void Tick()
    {
        if (!Settings.ShowAreaInfo.Value) return;
        var now = Environment.TickCount64;
        if (now < _nextReadAt) return;
        _nextReadAt = now + 250;

        try
        {
            var area = GameController.Reader.ReadAreaSummary();
            var (awake, sleeping) = area is null ? (0, 0) : GameController.Reader.ReadEntityCounts();
            _snapshot = new Snapshot(area, GameController.WorldArea?.Name ?? "", awake, sleeping);
        }
        catch
        {
            // Keep showing the previous snapshot if one read fails.
        }
    }

    /// <summary>Runs on the UI thread every frame. Only draws; it never reads game memory.</summary>
    public override void Render()
    {
        float x = Settings.X.Value;
        float y = Settings.Y.Value;
        using var hud = Graphics.Hud(new(Settings.X.Value, Settings.Y.Value));

        var p = GameController.LocalPlayer;
        if (p is null)
        {
            Graphics.DrawText($"Waiting: {GameController.Status}", x, y, 0xFFFFC800);
            return;
        }

        var who = string.IsNullOrEmpty(p.Name) ? "Player" : p.Name;
        Graphics.DrawText($"{who}   level {p.Level}", x, y, 0xFFFFFFFF);
        y += 26;

        y = DrawVital(x, y, "Life", p.LifeCurrent, p.LifeMax, 0xFFFF6060, 0xFFC02828);
        if (p.ManaMax > 0)
            y = DrawVital(x, y, "Mana", p.ManaCurrent, p.ManaMax, 0xFF6090FF, 0xFF2848C0);
        if (p.EsMax > 0)
            y = DrawVital(x, y, "Energy shield", p.EsCurrent, p.EsMax, 0xFF80E0FF, 0xFF3898B8);

        if (!Settings.ShowAreaInfo.Value) return;
        var snap = _snapshot;
        if (snap?.Area is { } area)
        {
            var name = snap.AreaName.Length > 0 ? $"{snap.AreaName}   " : "";
            Graphics.DrawText($"{name}Area level {area.Level}   hash 0x{area.Hash:X}", x, y, 0xFFCCCCCC);
            y += 20;
            Graphics.DrawText($"Entities: {snap.Awake} awake, {snap.Sleeping} sleeping", x, y, 0xFFCCCCCC);
        }
    }

    /// <summary>Draws a labelled bar and returns the Y position for whatever comes next.</summary>
    private float DrawVital(float x, float y, string label, int current, int max, uint textColor, uint barColor)
    {
        float width = Settings.BarWidth.Value;
        const float height = 12f;

        Graphics.DrawText($"{label} {current}/{max}", x, y, textColor);
        var barY = y + 22;

        Graphics.DrawBox(x, barY, width, height, 0xFF202020);
        if (max > 0)
        {
            var fraction = Math.Clamp(current / (float)max, 0f, 1f);
            Graphics.DrawBox(x, barY, width * fraction, height, barColor);
        }
        Graphics.DrawFrame(x, barY, width, height, 0xFFFFFFFF);

        return barY + height + 10;
    }
}
