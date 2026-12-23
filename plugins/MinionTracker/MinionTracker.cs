using System.Drawing;
using System.Numerics;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Entities.Components;

namespace MinionTracker;

public sealed class MinionTrackerSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(true);
    [Menu("Panel X")] public RangeNode<int> X { get; set; } = new(20, 0, 3840);
    [Menu("Panel Y")] public RangeNode<int> Y { get; set; } = new(260, 0, 2160);
    [Menu("Hide when empty", "Do not draw the panel when no minions/deployed entities are active")]
    public ToggleNode HideWhenEmpty { get; set; } = new(true);
    [Menu("Alert on minion drop", "Log and optionally beep when total deployed count decreases")]
    public ToggleNode AlertOnDrop { get; set; } = new(false);
    [Menu("Alert sound", "Play a beep via PluginNotifier when total count drops")]
    public ToggleNode AlertSound { get; set; } = new(true);
    [Menu("Text colour")] public ColorNode TextColor { get; set; } = new(Color.FromArgb(255, 190, 235, 255));
}

/// <summary>
/// Compact on-screen panel showing active deployed entities/minions grouped by skill name, using the live-verified
/// <see cref="Actor.DeployedEntities"/> and <see cref="Actor.ActiveSkills"/> readers.
/// </summary>
public sealed class MinionTrackerPlugin : BaseSettingsPlugin<MinionTrackerSettings>
{
    private sealed record Snapshot(int Total, IReadOnlyList<(string SkillName, int Count)> Groups);

    private volatile Snapshot _snapshot = new(0, Array.Empty<(string, int)>());
    private int _previousTotal;

    public override string PluginName => "Minion tracker";

    public override void AreaChange(int areaChangeCount)
    {
        _previousTotal = 0;
        _snapshot = new Snapshot(0, Array.Empty<(string, int)>());
    }

    public override void Tick()
    {
        var player = GameController.Player;
        var actor = player?.GetComponent<Actor>();
        if (actor is null)
        {
            _snapshot = new Snapshot(0, Array.Empty<(string, int)>());
            return;
        }

        var deployed = actor.DeployedEntities;
        var skillNames = new Dictionary<int, string>();
        foreach (var s in actor.ActiveSkills)
        {
            if (s.SkillId <= 0) continue;
            var label = s.DisplayedName.Length > 0 ? s.DisplayedName : (s.ActiveSkillId.Length > 0 ? s.ActiveSkillId : s.GrantedEffectId);
            if (!string.IsNullOrEmpty(label))
                skillNames.TryAdd(s.SkillId, label);
        }

        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in deployed)
        {
            var name = skillNames.TryGetValue(d.ActiveSkillsDatId, out var resolved)
                ? resolved
                : $"Skill {d.ActiveSkillsDatId}";
            counts[name] = counts.GetValueOrDefault(name) + 1;
        }

        var total = deployed.Count;
        if (Settings.AlertOnDrop.Value && total < _previousTotal && _previousTotal > 0)
        {
            Notifier?.Log(PluginName, $"Minion count dropped: {_previousTotal} -> {total}");
            if (Settings.AlertSound.Value)
                Notifier?.TryBeep(520, 120, 1000);
        }
        _previousTotal = total;

        var groups = counts
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => (kv.Key, kv.Value))
            .ToList();

        _snapshot = new Snapshot(total, groups);
    }

    public override void Render()
    {
        var snap = _snapshot;
        if (Settings.HideWhenEmpty.Value && snap.Total == 0) return;

        var origin = new Vector2(Settings.X.Value, Settings.Y.Value);
        using var hud = Graphics.Hud(origin);
        var lineHeight = 18f;
        var lines = new List<string>(snap.Groups.Count + 1)
        {
            $"Minions ({snap.Total})"
        };
        foreach (var (skill, count) in snap.Groups)
            lines.Add($"  {skill}: {count}");

        var maxWidth = 120f;
        foreach (var line in lines)
            maxWidth = Math.Max(maxWidth, Graphics.MeasureText(line).X);

        var box = new RectangleF(origin.X - 6f, origin.Y - 4f, maxWidth + 14f, lines.Count * lineHeight + 8f);
        Graphics.DrawBox(box, Color.FromArgb(185, 16, 20, 28));
        Graphics.DrawFrame(box, Color.FromArgb(200, 110, 165, 200));

        for (var i = 0; i < lines.Count; i++)
        {
            var color = i == 0 ? Color.White : Settings.TextColor.Value;
            Graphics.DrawText(lines[i], new Vector2(origin.X, origin.Y + i * lineHeight), color);
        }
    }
}
