using System.Drawing;
using System.Numerics;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Game;

namespace XpBar;

public sealed class XpBarSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(true);
    [Menu("Bar X")] public RangeNode<int> X { get; set; } = new(20, 0, 3840);
    [Menu("Bar Y")] public RangeNode<int> Y { get; set; } = new(190, 0, 2160);
    [Menu("Bar width")] public RangeNode<int> BarWidth { get; set; } = new(200, 50, 800);
    [Menu("Bar height")] public RangeNode<int> BarHeight { get; set; } = new(12, 4, 40);
    [Menu("Show numbers", "Current and next-level experience, as in the in-game tooltip")]
    public ToggleNode ShowNumbers { get; set; } = new(true);
    [Menu("Show percent")] public ToggleNode ShowPercent { get; set; } = new(true);
    [Menu("Percent decimals")] public RangeNode<int> PercentDecimals { get; set; } = new(1, 0, 3);
    [Menu("Bar colour")] public ColorNode BarColor { get; set; } = new(Color.FromArgb(255, 200, 168, 48));
    [Menu("Text colour")] public ColorNode TextColor { get; set; } = new(Color.FromArgb(255, 240, 220, 120));
}

/// <summary>
/// Experience bar in the style of the life and mana bars of the status panel. The game stores total experience;
/// the progress inside the current level comes from <see cref="ExperienceTable"/>. Draw-only: it reads the
/// GameController's snapshot of the local player and never touches game memory.
/// </summary>
public sealed class XpBarPlugin : BaseSettingsPlugin<XpBarSettings>
{
    public override string PluginName => "XP bar";

    public override void Render()
    {
        var origin = new Vector2(Settings.X.Value, Settings.Y.Value);
        var player = GameController.LocalPlayer;
        if (player is null)
        {
            Graphics.DrawText($"Waiting: {GameController.Status}", origin, Color.Orange);
            return;
        }

        var (level, current, needed, fraction) = ExperienceTable.Progress(player.Experience);
        var atMax = level >= ExperienceTable.MaxLevel;

        var text = $"Experience  level {level}";
        if (atMax) text += "  (max)";
        else
        {
            if (Settings.ShowNumbers.Value) text += $"   {current:N0} / {needed:N0}";
            if (Settings.ShowPercent.Value) text += $"   {(fraction * 100f).ToString("F" + Settings.PercentDecimals.Value)}%";
        }
        Graphics.DrawText(text, origin, Settings.TextColor.Value);

        float width = Settings.BarWidth.Value, height = Settings.BarHeight.Value;
        var bar = new RectangleF(origin.X, origin.Y + 22, width, height);
        Graphics.DrawBox(bar, Color.FromArgb(255, 32, 32, 32));
        Graphics.DrawBox(new RectangleF(bar.X, bar.Y, width * fraction, bar.Height), Settings.BarColor.Value);
        Graphics.DrawFrame(bar, Color.White);
    }
}
