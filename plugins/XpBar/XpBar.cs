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
    [Menu("Show XP/hour", "Rolling experience gain per hour for the current session")]
    public ToggleNode ShowXpPerHour { get; set; } = new(true);
    [Menu("Show time to level", "Estimated time until next level at the current XP/hour rate")]
    public ToggleNode ShowTimeToLevel { get; set; } = new(true);
    [Menu("Show session XP", "Total experience gained since session start")]
    public ToggleNode ShowSessionGained { get; set; } = new(false);
    [Menu("Reset session", "Clears the current XP/hour timer and baseline")]
    public ButtonNode ResetSession { get; set; } = new();
}

/// <summary>
/// Experience bar in the style of the life and mana bars of the status panel. The game stores total experience;
/// the progress inside the current level comes from <see cref="ExperienceTable"/>. Draw-only: it reads the
/// GameController's snapshot of the local player and never touches game memory.
/// </summary>
public sealed class XpBarPlugin : BaseSettingsPlugin<XpBarSettings>
{
    private sealed record SessionSnapshot(
        long Gained,
        double ElapsedSeconds,
        double XpPerHour,
        TimeSpan? TimeToLevel);

    private string? _sessionPlayer;
    private long _sessionStartXp;
    private long _sessionStartAt;
    private volatile SessionSnapshot? _session;

    public override string PluginName => "XP bar";

    public override bool Initialise()
    {
        Settings.ResetSession.OnPressed += ResetSessionTracking;
        return true;
    }

    public override void OnClose()
    {
        Settings.ResetSession.OnPressed -= ResetSessionTracking;
    }

    private void ResetSessionTracking()
    {
        _sessionPlayer = null;
        _sessionStartXp = 0;
        _sessionStartAt = 0;
        _session = null;
    }

    public override void Tick()
    {
        var player = GameController.LocalPlayer;
        if (player is null)
        {
            _session = null;
            return;
        }

        var now = Environment.TickCount64;
        if (_sessionPlayer is null || !string.Equals(_sessionPlayer, player.Name, StringComparison.Ordinal))
        {
            _sessionPlayer = player.Name;
            _sessionStartXp = player.Experience;
            _sessionStartAt = now;
            _session = new SessionSnapshot(0, 0, 0, null);
            return;
        }

        var gained = Math.Max(0L, player.Experience - _sessionStartXp);
        var elapsedSeconds = Math.Max(0.0, (now - _sessionStartAt) / 1000.0);
        var xpPerHour = elapsedSeconds >= 5.0 && gained > 0 ? gained / (elapsedSeconds / 3600.0) : 0.0;

        var (level, current, needed, _) = ExperienceTable.Progress(player.Experience);
        TimeSpan? eta = null;
        if (level < ExperienceTable.MaxLevel && xpPerHour > 0.0)
        {
            var remaining = Math.Max(0L, needed - current);
            var hours = remaining / xpPerHour;
            if (hours is > 0.0 and < 10000.0)
                eta = TimeSpan.FromHours(hours);
        }

        _session = new SessionSnapshot(gained, elapsedSeconds, xpPerHour, eta);
    }

    public override void Render()
    {
        var origin = new Vector2(Settings.X.Value, Settings.Y.Value);
        using var hud = Graphics.Hud(origin);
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

        var session = _session;
        if (session is not null && (Settings.ShowXpPerHour.Value || Settings.ShowTimeToLevel.Value || Settings.ShowSessionGained.Value))
        {
            var parts = new List<string>(3);
            if (Settings.ShowXpPerHour.Value && session.XpPerHour > 0)
                parts.Add($"{FormatCompact(session.XpPerHour)} XP/h");
            if (Settings.ShowTimeToLevel.Value && !atMax && session.TimeToLevel is { } eta)
                parts.Add($"TTL {FormatDuration(eta)}");
            if (Settings.ShowSessionGained.Value && session.Gained > 0)
                parts.Add($"+{FormatCompact(session.Gained)} session");

            if (parts.Count > 0)
                Graphics.DrawText(string.Join("   ", parts), new Vector2(origin.X, bar.Bottom + 4), Settings.TextColor.Value);
        }
    }

    private static string FormatCompact(double value) => value switch
    {
        >= 1_000_000_000 => $"{value / 1_000_000_000:0.##}B",
        >= 1_000_000 => $"{value / 1_000_000:0.##}M",
        >= 1_000 => $"{value / 1_000:0.#}K",
        _ => $"{value:0}"
    };

    private static string FormatDuration(TimeSpan ts) => ts.TotalHours >= 1
        ? $"{(int)ts.TotalHours}h {ts.Minutes:D2}m"
        : ts.TotalMinutes >= 1
            ? $"{ts.Minutes}m {ts.Seconds:D2}s"
            : $"{ts.Seconds}s";
}
