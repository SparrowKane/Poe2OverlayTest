using System.Drawing;
using System.Numerics;
using Poe2Overlay.Core.Api;

namespace ApiDemo;

public sealed class ApiDemoSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(true);
    public ToggleNode ShowLifeBar { get; set; } = new(true);
    [Menu("Bar width", "Width of the life bar in pixels")]
    public RangeNode<int> BarWidth { get; set; } = new(220, 50, 600);
    [Menu("Life bar X")]
    public RangeNode<int> X { get; set; } = new(20, 0, 3840);
    [Menu("Life bar Y")]
    public RangeNode<int> Y { get; set; } = new(300, 0, 2160);
    public ColorNode BarColor { get; set; } = new(Color.FromArgb(255, 192, 40, 40));
}

/// <summary>
/// Smallest plugin written against the ExileCore-style API: settings class, menu, GameController snapshots and
/// Graphics. It draws a life bar from <c>GameController.LocalPlayer</c> and never reads game memory itself.
/// </summary>
public sealed class ApiDemoPlugin : BaseSettingsPlugin<ApiDemoSettings>
{
    public override string PluginName => "API demo";

    public override void Render()
    {
        if (!Settings.ShowLifeBar.Value) return;

        var p = GameController.LocalPlayer;
        var origin = new Vector2(Settings.X.Value, Settings.Y.Value);
        using var hud = Graphics.Hud(origin);
        if (p is null || p.LifeMax <= 0)
        {
            Graphics.DrawText($"Waiting: {GameController.Status}", origin, Color.Orange);
            return;
        }

        float width = Settings.BarWidth.Value;
        var fraction = Math.Clamp(p.LifeCurrent / (float)p.LifeMax, 0f, 1f);
        Graphics.DrawText($"Life {p.LifeCurrent}/{p.LifeMax}", origin, Color.White);
        var bar = new RectangleF(origin.X, origin.Y + 20, width, 12);
        Graphics.DrawBox(bar, Color.FromArgb(255, 32, 32, 32));
        Graphics.DrawBox(new RectangleF(bar.X, bar.Y, width * fraction, bar.Height), Settings.BarColor.Value);
        Graphics.DrawFrame(bar, Color.White);
    }
}
