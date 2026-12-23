using System.Drawing;
using System.Numerics;
using GameHelper.Plugin;
using Poe2Overlay.Core.Api;

namespace GameHelper2Demo;

public sealed class GameHelper2DemoSettings : IPSettings
{
    public ToggleNode Enable { get; set; } = new(false);

    [Menu("Show area name", "Display the current WorldAreas.dat area name when resolved.")]
    public ToggleNode ShowAreaName { get; set; } = new(true);

    [Menu("Show entity count", "Display valid entity count from Core.States.InGameStateObject.CurrentAreaInstance.")]
    public ToggleNode ShowEntityCount { get; set; } = new(true);

    [Menu("Show player vitals", "Display local player HP/ES/Mana via Core.GetLocalPlayerLife().")]
    public ToggleNode ShowPlayerVitals { get; set; } = new(true);

    [Menu("Show buff count", "Display active buff count via Core.GetLocalPlayerBuffs().")]
    public ToggleNode ShowBuffCount { get; set; } = new(true);

    [Menu("Panel X", "Horizontal position in pixels.")]
    public RangeNode<int> X { get; set; } = new(20, 0, 3840);

    [Menu("Panel Y", "Vertical position in pixels.")]
    public RangeNode<int> Y { get; set; } = new(140, 0, 2160);

    [Menu("Text color")]
    public ColorNode TextColor { get; set; } = new(Color.White);
}

// Written the way a GameHelper2 plugin is written: PCore<TSettings>, IPSettings, OnEnable/OnDisable, DrawUI(),
// and Core.States.InGameStateObject. Serves as the verification and template for porting GH2 plugins.
public sealed class GameHelper2Demo : PCore<GameHelper2DemoSettings>
{
    private volatile string _line = "GH2 demo: waiting";
    private volatile string _vitalsLine = "";

    public override string PluginName => "GameHelper2 demo";

    public override void OnEnable(bool isGameOpened) =>
        Core.Log($"[GameHelper2Demo] Enabled (inGame={isGameOpened})");

    public override void OnDisable() =>
        Core.Log("[GameHelper2Demo] Disabled");

    public override void Tick()
    {
        var area = Core.States.InGameStateObject.CurrentAreaInstance;
        if (area.Address == 0)
        {
            _line = $"GH2 demo: {Core.States.Status}";
            _vitalsLine = "";
            return;
        }

        var parts = new List<string> { $"Area lvl {area.AreaLevel} (#{area.AreaHash:X8})" };
        if (Settings.ShowAreaName && area.CurrentAreaName.Length > 0)
            parts.Insert(0, area.CurrentAreaName);
        if (Settings.ShowEntityCount)
            parts.Add($"{area.ValidEntities.Count} entities");
        if (Settings.ShowBuffCount)
            parts.Add($"{Core.GetLocalPlayerBuffs().Count} buffs");

        _line = string.Join("  |  ", parts);

        if (Settings.ShowPlayerVitals && Core.GetLocalPlayerLife() is { } life)
        {
            var hp = life.Health;
            var mana = life.Mana;
            var es = life.EnergyShield;
            _vitalsLine = es.Total > 0
                ? $"HP {hp.Current}/{hp.Total}  |  ES {es.Current}/{es.Total}  |  Mana {mana.Current}/{mana.Total}"
                : $"HP {hp.Current}/{hp.Total}  |  Mana {mana.Current}/{mana.Total}";
        }
        else
        {
            _vitalsLine = "";
        }
    }

    public override void DrawUI()
    {
        var pos = new Vector2(Settings.X.Value, Settings.Y.Value);
        using var hud = Graphics.Hud(pos);
        var text = _vitalsLine.Length > 0 ? $"{_line}\n{_vitalsLine}" : _line;
        Graphics.DrawTextWithBackground(
            text,
            pos,
            Settings.TextColor.Value,
            Color.FromArgb(180, 18, 18, 22));
    }
}
