using System.Numerics;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Entities.Components;
using Poe2Overlay.Core.Game;
using Poe2Overlay.Core.Interaction;

namespace AutoFlask;

public sealed class AutoFlaskSettings : ISettings
{
    // Off until the owner turns it on, because it presses keys in the game.
    public ToggleNode Enable { get; set; } = new(false);
    public ToggleNode UseLife { get; set; } = new(true);
    [Menu("Life below (%)")] public RangeNode<int> LifePercent { get; set; } = new(60, 1, 99);
    public HotkeyNode LifeKey { get; set; } = new(Keys.D1);
    public ToggleNode UseMana { get; set; } = new(true);
    [Menu("Mana below (%)")] public RangeNode<int> ManaPercent { get; set; } = new(30, 1, 99);
    public HotkeyNode ManaKey { get; set; } = new(Keys.D2);
    [Menu("Least time between uses (ms)")] public RangeNode<int> Cooldown { get; set; } = new(1000, 250, 5000);
    [Menu("Queue recovery", "Use again while the last one is still working, if what is queued stays within the maximum")]
    public ToggleNode Queue { get; set; } = new(false);
    public ToggleNode PauseInChat { get; set; } = new(true);
    public ToggleNode ShowStatus { get; set; } = new(true);
    public RangeNode<int> StatusX { get; set; } = new(20, 0, 3840);
    public RangeNode<int> StatusY { get; set; } = new(290, 0, 2160);
}

/// <summary>
/// Drinks the life or mana flask when that pool runs low. Keys go through the shared sender, so they count towards
/// the input limit and are refused unless the game is the focused window.
/// </summary>
public sealed class AutoFlaskPlugin : BaseSettingsPlugin<AutoFlaskSettings>
{
    private readonly long[] _next = new long[2];
    private volatile string _status = "waiting";
    private readonly long[] _lastUse = new long[2];
    private readonly Flask[] _flasks = new Flask[2];

    // Amount and Seconds are 0 when unknown; Cost is the charges one use takes.
    private readonly record struct Flask(nint Item, long ReadAt, int Amount, float Seconds, int Cost, bool Instant,
        int ItemAmount);

    public override string PluginName => "Auto flask";

    public override void Tick()
    {
        var player = GameController.Player;
        var area = GameController.WorldArea;
        var ui = GameController.IngameState;
        if (player?.GetComponent<Life>() is not { } life || area is null || ui is null) { _status = "waiting"; return; }
        if (area.IsTown || area.Id.StartsWith("Hideout", StringComparison.OrdinalIgnoreCase)) { _status = "paused: town or hideout"; return; }
        if (life.Health.Current <= 0) { _status = "paused: dead"; return; }
        if (Settings.PauseInChat.Value && ui.IsOpen(UiNames.Chat)) { _status = "paused: chat open"; return; }

        var lifeState = Settings.UseLife.Value
            ? Use(0, "life", life.Health, Settings.LifePercent.Value, Settings.LifeKey.Value) : "off";
        var manaState = Settings.UseMana.Value
            ? Use(1, "mana", life.Mana, Settings.ManaPercent.Value, Settings.ManaKey.Value) : "off";
        _status = $"life {lifeState}, mana {manaState}";
    }

    // slot: 0 is the life flask, 1 the mana flask, as in the flask inventory.
    private string Use(int slot, string effect, Vital vital, int below, Keys key)
    {
        var flask = GameController.ServerData?.GetInventory(InventoryId.Flask)?.Items.FirstOrDefault(i => i.SlotX == slot);
        if (flask is null) return "no flask";
        var info = Details(slot, flask);
        if (info.Cost <= 0) return "charge cost unknown";
        var numbers = $"{flask.Charges} charges, {info.Cost} per use" +
                      (info.Instant ? ", instant" : info.Amount > 0 ? $", {info.ItemAmount} over {info.Seconds:0.0}s" : "") +
                      (info.Amount != info.ItemAmount ? $" ({info.Amount} with your bonuses)" : "");
        if (flask.Charges < info.Cost) return $"not enough charges ({numbers})";
        // Reserved life or mana cannot be refilled, so it is left out of the percentage.
        if (vital.Unreserved <= 0 || vital.Current * 100 >= vital.Unreserved * below) return $"ready ({numbers})";
        var now = Environment.TickCount64;
        var prefix = "flask_effect_" + effect;
        var effects = GameController.Player?.GetComponent<Buffs>()?.StatusEffects
            .Where(b => b.Name.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        var running = effects is { Count: > 0 };
        // A use just sent may not show as an effect yet.
        if (now - _lastUse[slot] < 300) return $"cooling down ({numbers})";

        if (!info.Instant)
        {
            if (!Settings.Queue.Value || info.Amount <= 0 || info.Seconds <= 0)
            {
                if (running) return $"active ({numbers})";
            }
            else
            {
                // The game keeps each waiting use as its own effect with its time left, so their sum is what is queued.
                var seconds = effects?.Where(b => float.IsFinite(b.TimeLeft) && b.TimeLeft is > 0 and < 60).Sum(b => b.TimeLeft) ?? 0;
                var queued = seconds > 0 ? info.Amount * seconds / info.Seconds : 0;
                // With nothing queued a use is always allowed, even for a flask larger than the pool.
                if (queued > 0 && queued + info.Amount > vital.Unreserved) return $"queue full, {queued:0} waiting ({numbers})";
            }
        }
        if (now < _next[slot]) return "cooling down";
        if (!InputControl.Shared.TryTapKey(key))
        {
            _next[slot] = now + 100;
            return "refused (focus or input limit)";
        }
        _next[slot] = now + Settings.Cooldown.Value;
        _lastUse[slot] = now;
        return $"used ({numbers})";
    }

    // Base values from RePoE, changed by the flask's own mods and the character's flask stats. Item quality is not read.
    private Flask Details(int slot, InventoryItemInfo item)
    {
        var now = Environment.TickCount64;
        var known = _flasks[slot];
        if (known.Item != item.ItemEntityAddress || now - known.ReadAt >= 1000)
        {
            var local = new Dictionary<string, int>();
            foreach (var mod in GameController.GetItemInfo(item.ItemEntityAddress)?.Mods ?? Array.Empty<ItemMod>())
                if (RePoEData.TryGetMod(mod.Id, out var data))
                    for (var i = 0; i < Math.Min(data.Stats.Count, mod.Values.Count); i++)
                        local[data.Stats[i]] = local.GetValueOrDefault(data.Stats[i]) + mod.Values[i];
            var stats = GameController.Player?.GetComponent<Stats>();
            float Local(string id) => 1 + local.GetValueOrDefault(id) / 100f;
            float Own(string id) => 1 + (stats?.GetValue(id) ?? 0) / 100f;

            var kind = slot == 0 ? "life" : "mana";
            var amount = (slot == 0 ? item.RePoE?.LifePerUse : item.RePoE?.ManaPerUse) ?? 0;
            var total = amount * Local("local_flask_amount_to_recover_+%") * Local($"local_flask_{kind}_to_recover_+%") *
                        Own($"flask_{kind}_to_recover_positive_percentage");
            var speed = Local("local_flask_recovery_speed_+%") * Own("flask_recovery_speed_positive_percentage") *
                        Own($"flask_{kind}_recovery_rate_positive_percentage");
            var time = (item.RePoE?.DurationMs ?? 0) / 10f * Local("local_flask_duration_+%_final") / Math.Max(0.1f, speed);
            var cost = (int)Math.Ceiling(item.ChargesPerUse * Local("local_charges_used_+%") *
                                         Own("flask_charges_used_positive_percentage") - 0.001f);
            var itemAmount = (int)(amount * Local("local_flask_amount_to_recover_+%") * Local($"local_flask_{kind}_to_recover_+%"));
            known = _flasks[slot] = new Flask(item.ItemEntityAddress, now, (int)total, time, cost,
                local.ContainsKey("local_flask_recovers_instantly"), itemAmount);
        }

        return known;
    }

    public override void Render()
    {
        if (!Settings.ShowStatus.Value) return;
        var at = new Vector2(Settings.StatusX.Value, Settings.StatusY.Value);
        using var hud = Graphics.Hud(at);
        Graphics.DrawText("Auto flask: " + _status, at, 0xFFB0B0B0);
    }
}
