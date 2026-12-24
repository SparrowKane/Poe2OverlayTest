using GameHelper.Plugin;
using Poe2Overlay.Core.Api;

namespace GameHelper2Demo;

public sealed class GameHelper2DemoSettings : IPSettings
{
    public ToggleNode Enable { get; set; } = new(false);
}

// A template for porting GameHelper2 plugins, and the check that the compatibility layer loads. It draws nothing:
// area, entity count and vitals are on the Status panel, buffs on the Buff list.
public sealed class GameHelper2Demo : PCore<GameHelper2DemoSettings>
{
    public override string PluginName => "GameHelper2 demo";

    public override void OnEnable(bool isGameOpened) =>
        Core.Log($"[GameHelper2Demo] Enabled (inGame={isGameOpened})");

    public override void OnDisable() =>
        Core.Log("[GameHelper2Demo] Disabled");

    public override void DrawUI() { }
}
