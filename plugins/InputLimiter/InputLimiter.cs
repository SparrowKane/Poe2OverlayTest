using System.Numerics;
using ImGuiNET;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Interaction;

namespace InputLimiter;

public sealed class InputLimiterSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(true);
    [Menu("Actions per second", "Everything sent to the game within one second, your presses included")]
    public RangeNode<int> Allowed { get; set; } = new(10, 1, 50);
    [Menu("Kept free for you", "Part of the limit that plugins never use")]
    public RangeNode<int> Reserve { get; set; } = new(2, 0, 20);
    [Menu("Temporary limit", "Your actions per second after a kick your input caused")]
    public RangeNode<int> Temporary { get; set; } = new(5, 1, 50);
    [Menu("Temporary limit seconds")]
    public RangeNode<int> TemporarySeconds { get; set; } = new(45, 30, 60);
    [Menu("Warning X")] public RangeNode<int> X { get; set; } = new(40, 0, 3840);
    [Menu("Warning Y")] public RangeNode<int> Y { get; set; } = new(160, 0, 2160);
}

/// <summary>
/// Sets the limit of the shared sender (<see cref="InputControl"/>) and handles "too many actions" kicks: a warning,
/// then a temporary limit on the owner's input or a lower limit, depending on who caused it.
/// </summary>
public sealed class InputLimiterPlugin : BaseSettingsPlugin<InputLimiterSettings>
{
    private const long WarningMs = 90_000;

    private readonly InputControl _input = InputControl.Shared;
    private KickLogWatcher? _log;
    private long _polledAt;
    private volatile string[] _warning = Array.Empty<string>();
    private long _warningUntil;
    private volatile bool _lowered;
    private volatile bool _undoRequested;
    private volatile bool _testRequested;

    public override string PluginName => "Input Limiter";

    public override bool Initialise()
    {
        _log = _input.GameLogPath is { } path ? new KickLogWatcher(path) : null;
        GameController.Log(_log?.Found == true ? $"[input] watching {_log.FilePath}"
            : $"[input] game log not found: {_log?.FilePath ?? "the game folder is unknown"}");
        Apply();
        _input.Start();
        return true;
    }

    public override void OnClose() => _input.Stop();

    public override void Tick()
    {
        var now = Environment.TickCount64;
        if (_undoRequested) Undo();
        if (_testRequested) ShowTestWarning(now);
        Apply();
        _input.KeepAlive();
        if (now - _polledAt < 500) return;
        _polledAt = now;
        if (_log?.Poll() == true) OnKick(now);
    }

    private void Apply()
    {
        _input.Limiter.Limit = Settings.Allowed.Value;
        _input.Limiter.Reserve = Settings.Reserve.Value;
        _input.Limiter.TemporaryLimit = Settings.Temporary.Value;
    }

    private void OnKick(long now)
    {
        var found = _input.Limiter.Diagnose(now);
        var counts = $"Busiest second before it: {found.OwnerActions} of yours, {found.PluginActions} from plugins.";
        _lowered = false;
        switch (found.Cause)
        {
            case KickCause.Owner:
                _input.Limiter.StartTemporaryLimit(now, Settings.TemporarySeconds.Value * 1000L);
                _warning = new[] { "Kicked: your input was too fast.", counts,
                    $"Your input is limited to {Settings.Temporary.Value} a second for {Settings.TemporarySeconds.Value} s." };
                break;
            case KickCause.Plugins:
                var before = Settings.Allowed.Value;
                Settings.Allowed.Value = before - 1;
                _lowered = Settings.Allowed.Value != before;
                _warning = new[] { "Kicked: plugin actions were too fast.", counts,
                    $"Actions per second: {before} -> {Settings.Allowed.Value}. You can undo this in the menu." };
                break;
            default:
                _warning = new[] { "Kicked for too many actions.", "No actions were counted, so nothing was changed." };
                break;
        }
        _warningUntil = now + WarningMs;
        GameController.Log($"[input] {string.Join(" ", _warning)}");
    }

    // Shows the warning box without a kick and changes no limit.
    private void ShowTestWarning(long now)
    {
        _testRequested = false;
        _lowered = false;
        _warning = new[] { "Test warning: no kick happened and nothing was changed." };
        _warningUntil = now + 15_000;
        GameController.Log("[input] test warning shown.");
    }

    private void Undo()
    {
        _undoRequested = false;
        _input.Limiter.EndTemporaryLimit();
        if (_lowered) Settings.Allowed.Value += 1;
        _lowered = false;
        _warning = Array.Empty<string>();
    }

    public override void Render()
    {
        var now = Environment.TickCount64;
        var lines = _warning;
        var left = _input.Limiter.TemporaryMsLeft(now);
        if (lines.Length == 0 || (now > _warningUntil && left == 0)) return;
        if (left > 0) lines = lines.Append($"Temporary limit: {(left + 999) / 1000} s left.").ToArray();

        var origin = new Vector2(Settings.X.Value, Settings.Y.Value);
        using var scope = Graphics.Hud(origin);
        var sizes = lines.Select(Graphics.MeasureText).ToArray();
        var step = sizes.Max(s => s.Y) + 4;
        Graphics.DrawBox(origin.X, origin.Y, sizes.Max(s => s.X) + 16, step * lines.Length + 12, 0xE0401010);
        for (var i = 0; i < lines.Length; i++)
            Graphics.DrawText(lines[i], origin.X + 8, origin.Y + 8 + step * i, 0xFFFFE080);
    }

    public override void DrawSettings()
    {
        base.DrawSettings();
        ImGui.Separator();
        ImGui.TextUnformatted(!Settings.Enable.Value ? "Off: your input is not limited and plugins cannot act."
            : _input.Active ? "Counting input." : "Not counting input, so plugins cannot act.");
        ImGui.TextUnformatted(_log?.Found == true ? "Watching the game log for kicks." : "Game log not found: kicks cannot be detected.");
        if (_log is { } log)
        {
            ImGui.TextUnformatted(log.FilePath);
            ImGui.TextUnformatted($"New log lines read: {log.LinesRead}");
            if (log.Error is { } error) ImGui.TextUnformatted($"Cannot read the log: {error}");
        }
        if (ImGui.Button("Show a test warning")) _testRequested = true;
        foreach (var line in _warning) ImGui.TextUnformatted(line);
        // Applied on the tick thread, which owns the warning and the settings changes.
        if (_warning.Length > 0 && ImGui.Button("Undo the change and clear")) _undoRequested = true;
    }
}
