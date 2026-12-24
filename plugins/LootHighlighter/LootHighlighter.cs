using System.Collections.Concurrent;
using System.Drawing;
using System.Numerics;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Entities.Components;

namespace LootHighlighter;

public sealed class LootHighlighterSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(true);
    public ToggleNode ShowCurrency { get; set; } = new(true);
    public ToggleNode ShowUnique { get; set; } = new(true);
    public ToggleNode ShowRare { get; set; } = new(true);
    public ToggleNode ShowMagic { get; set; } = new(false);
    public ToggleNode ShowNormal { get; set; } = new(false);
    [Menu("Show item drop level", "Append the base item's drop level (from RePoE) to each label")]
    public ToggleNode ShowDropLevel { get; set; } = new(false);
    [Menu("Show distance", "Append distance in world units to each label")]
    public ToggleNode ShowDistance { get; set; } = new(false);
    [Menu("Max distance", "Ignore ground items further away than this (world units)")]
    public RangeNode<int> MaxDistance { get; set; } = new(2000, 100, 6000);
    [Menu("Alert on unique drops", "Log and optionally beep when a unique world item appears")]
    public ToggleNode AlertUnique { get; set; } = new(true);
    [Menu("Alert on currency drops", "Log and optionally beep when a currency world item appears")]
    public ToggleNode AlertCurrency { get; set; } = new(false);
    [Menu("Alert sound", "Play a beep via PluginNotifier when a drop alert triggers")]
    public ToggleNode AlertSound { get; set; } = new(true);
}

/// <summary>
/// Highlights ground drops using the live-verified <see cref="WorldItem"/>, <see cref="Base"/>, <see cref="Stack"/>,
/// and <see cref="Mods"/> components, with optional deduplicated drop alerts via <see cref="BaseSettingsPlugin{TSettings}.Notifier"/>.
/// </summary>
public sealed class LootHighlighterPlugin : BaseSettingsPlugin<LootHighlighterSettings>
{
    private sealed record ItemLabel(Vector3 WorldPos, string Text, Color Color, bool IsImportant);

    private readonly ConcurrentDictionary<Entity, byte> _worldItems = new();
    private readonly HashSet<uint> _alertedIds = new();
    private volatile IReadOnlyList<ItemLabel> _labels = Array.Empty<ItemLabel>();

    public override string PluginName => "Loot highlighter";

    public override void EntityAdded(Entity entity)
    {
        if (entity.Kind == EntityKind.WorldItem)
            _worldItems[entity] = 0;
    }

    public override void EntityRemoved(Entity entity) => _worldItems.TryRemove(entity, out _);

    public override void AreaChange(int areaChangeCount)
    {
        _worldItems.Clear();
        _alertedIds.Clear();
        _labels = Array.Empty<ItemLabel>();
    }

    public override void Tick()
    {
        var player = GameController.Player;
        if (player is null)
        {
            _labels = Array.Empty<ItemLabel>();
            return;
        }

        var maxDistance = (float)Settings.MaxDistance.Value;
        var next = new List<ItemLabel>();

        foreach (var entity in _worldItems.Keys)
        {
            if (!entity.IsValid) continue;
            var dist = entity.DistanceTo(player);
            if (dist > maxDistance) continue;
            if (entity.Pos is not { } pos) continue;

            var wi = entity.GetComponent<WorldItem>();
            var item = wi?.ReadItemEntity(GameController.Reader);
            if (item is null) continue;

            var baseComp = item.GetComponent<Base>();
            var itemClass = baseComp?.RePoEItem?.ItemClass ?? "";
            var isCurrency = itemClass.Contains("Currency", StringComparison.OrdinalIgnoreCase);
            var rarity = item.Rarity;

            if (!Wanted(rarity, isCurrency)) continue;

            var name = baseComp?.DisplayName;
            if (string.IsNullOrWhiteSpace(name))
                name = ShortName(item.Path);

            var stack = item.GetComponent<Stack>()?.Size ?? 0;
            var text = stack > 1 ? $"{name} x{stack}" : name;
            if (Settings.ShowDropLevel.Value && baseComp?.RePoEItem is { DropLevel: > 0 } info)
                text += $" (lvl {info.DropLevel})";
            if (Settings.ShowDistance.Value)
                text += $" ({dist:0})";

            var color = ColorFor(rarity, isCurrency);
            var important = rarity == Rarity.Unique || isCurrency;
            next.Add(new ItemLabel(pos, text, color, important));

            if (ShouldAlert(entity.Id, rarity, isCurrency))
            {
                Notifier?.Log(PluginName, $"{(rarity == Rarity.Unique ? "Unique" : "Currency")} drop: {name}{(stack > 1 ? $" x{stack}" : "")}");
                if (Settings.AlertSound.Value)
                    Notifier?.TryBeep(rarity == Rarity.Unique ? 1046 : 784, 140, 800);
            }
        }

        _labels = next;
    }

    public override void Render()
    {
        var labels = _labels;
        if (labels.Count == 0) return;
        var screen = GameController.ScreenSize;

        foreach (var label in labels)
        {
            if (GameController.WorldToScreen(label.WorldPos) is not { } p) continue;
            if (p.X < 0 || p.Y < 0 || p.X > screen.X || p.Y > screen.Y) continue;

            using var scaled = Graphics.At(p);
            var size = Graphics.MeasureText(label.Text);
            var box = new RectangleF(p.X - size.X * 0.5f - 4f, p.Y - size.Y - 12f, size.X + 8f, size.Y + 4f);
            Graphics.DrawBox(box, Color.FromArgb(205, 18, 18, 22));
            Graphics.DrawFrame(box, label.IsImportant ? label.Color : Color.FromArgb(180, 90, 90, 95));
            Graphics.DrawText(label.Text, new Vector2(box.X + 4f, box.Y + 2f), label.Color);
        }
    }

    private bool Wanted(Rarity rarity, bool isCurrency) => isCurrency
        ? Settings.ShowCurrency.Value
        : rarity switch
        {
            Rarity.Unique => Settings.ShowUnique.Value,
            Rarity.Rare => Settings.ShowRare.Value,
            Rarity.Magic => Settings.ShowMagic.Value,
            _ => Settings.ShowNormal.Value,
        };

    private bool ShouldAlert(uint entityId, Rarity rarity, bool isCurrency)
    {
        var trigger = (rarity == Rarity.Unique && Settings.AlertUnique.Value) ||
                      (isCurrency && Settings.AlertCurrency.Value);
        return trigger && _alertedIds.Add(entityId);
    }

    private static Color ColorFor(Rarity rarity, bool isCurrency)
    {
        if (rarity == Rarity.Unique) return Color.FromArgb(255, 255, 150, 50);
        if (isCurrency) return Color.FromArgb(255, 90, 235, 220);
        return rarity switch
        {
            Rarity.Rare => Color.FromArgb(255, 255, 225, 90),
            Rarity.Magic => Color.FromArgb(255, 120, 150, 255),
            _ => Color.FromArgb(255, 225, 225, 225),
        };
    }

    private static string ShortName(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash >= 0 ? path[(slash + 1)..] : path;
    }
}
