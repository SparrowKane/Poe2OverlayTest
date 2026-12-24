using System.Collections.Concurrent;
using System.Drawing;
using System.Numerics;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Entities.Components;

namespace MonsterOverlay;

public sealed class MonsterOverlaySettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(true);
    public ToggleNode ShowNormal { get; set; } = new(false);
    public ToggleNode ShowMagic { get; set; } = new(true);
    public ToggleNode ShowRare { get; set; } = new(true);
    public ToggleNode ShowUnique { get; set; } = new(true);
    [Menu("Max distance", "Ignore monsters further away than this (world units)")]
    public RangeNode<int> MaxDistance { get; set; } = new(1500, 100, 5000);
    [Menu("Bar width")]
    public RangeNode<int> BarWidth { get; set; } = new(64, 20, 200);
    public ToggleNode ShowName { get; set; } = new(true);
    [Menu("Alert on unique monsters", "Log and optionally beep when a unique monster enters range")]
    public ToggleNode AlertUnique { get; set; } = new(false);
    [Menu("Alert on rare monsters", "Log and optionally beep when a rare monster enters range")]
    public ToggleNode AlertRare { get; set; } = new(false);
    [Menu("Alert sound", "Play a beep via PluginNotifier when a monster alert triggers")]
    public ToggleNode AlertSound { get; set; } = new(true);
    [Menu("Show monster counts", "Living monsters loaded in the area, with how many are magic, rare and unique")]
    public ToggleNode ShowCounts { get; set; } = new(false);
    [Menu("Counts X")] public RangeNode<int> CountsX { get; set; } = new(560, 0, 3840);
    [Menu("Counts Y")] public RangeNode<int> CountsY { get; set; } = new(20, 0, 2160);
}

/// <summary>
/// Informational overlay: a small life bar over living monsters, coloured by rarity. Written entirely against the
/// ExileCore-style API (<c>GameController.EntityList</c>, <c>GetComponent&lt;Life&gt;()</c>, <c>Graphics</c>) and draws only.
/// </summary>
public sealed class MonsterOverlayPlugin : BaseSettingsPlugin<MonsterOverlaySettings>
{
    public override string PluginName => "Monster overlay";

    // Filled on the tick thread, drawn on the UI thread.
    private readonly ConcurrentDictionary<Entity, byte> _monsters = new();
    private readonly HashSet<uint> _alertedIds = new();
    private volatile string _counts = "";
    private long _nextCount;

    public override void EntityAdded(Entity entity)
    {
        if (entity.Kind == EntityKind.Monster && !entity.IsKnownFriendly) _monsters[entity] = 0;
    }

    public override void EntityRemoved(Entity entity) => _monsters.TryRemove(entity, out _);
    public override void AreaChange(int areaChangeCount)
    {
        _monsters.Clear();
        _alertedIds.Clear();
        _counts = "";
        _nextCount = 0;
    }

    private void UpdateCounts()
    {
        if (!Settings.ShowCounts.Value) { _counts = ""; return; }
        var now = Environment.TickCount64;
        if (now < _nextCount) return;
        _nextCount = now + 250;

        int total = 0, magic = 0, rare = 0, unique = 0;
        foreach (var monster in _monsters.Keys)
        {
            if (!monster.IsValid || !monster.IsAlive) continue;
            total++;
            switch (monster.Rarity)
            {
                case Rarity.Magic: magic++; break;
                case Rarity.Rare: rare++; break;
                case Rarity.Unique: unique++; break;
            }
        }
        _counts = $"Monsters {total}  |  Magic {magic}  |  Rare {rare}  |  Unique {unique}";
    }

    public override void Tick()
    {
        UpdateCounts();
        if (!Settings.AlertUnique.Value && !Settings.AlertRare.Value) return;
        var player = GameController.Player;
        if (player is null) return;
        var maxDistance = (float)Settings.MaxDistance.Value;

        foreach (var monster in _monsters.Keys)
        {
            if (!monster.IsValid) continue;
            if (monster.DistanceTo(player) > maxDistance) continue;
            var rarity = monster.Rarity;
            var trigger = (rarity == Rarity.Unique && Settings.AlertUnique.Value) ||
                          (rarity == Rarity.Rare && Settings.AlertRare.Value);
            if (!trigger || !_alertedIds.Add(monster.Id)) continue;

            var life = monster.GetComponent<Life>();
            if (life is { Health.Current: <= 0 }) continue;

            Notifier?.Log(PluginName, $"{rarity} monster nearby: {ShortName(monster.Path)}");
            if (Settings.AlertSound.Value)
                Notifier?.TryBeep(rarity == Rarity.Unique ? 987 : 659, 130, 1000);
        }
    }

    public override void Render()
    {
        var counts = _counts;
        if (Settings.ShowCounts.Value && counts.Length > 0)
        {
            var at = new Vector2(Settings.CountsX.Value, Settings.CountsY.Value);
            using var hud = Graphics.Hud(at);
            Graphics.DrawText(counts, at, Color.White);
        }

        var player = GameController.Player;
        if (player is null) return;
        var screen = GameController.ScreenSize;
        var maxDistance = (float)Settings.MaxDistance.Value;
        float width = Settings.BarWidth.Value;

        foreach (var monster in _monsters.Keys)
        {
            if (!monster.IsValid) continue;
            if (monster.DistanceTo(player) > maxDistance) continue;

            var rarity = monster.Rarity;
            if (!Wanted(rarity)) continue;

            var life = monster.GetComponent<Life>();
            if (life is null) continue;
            var health = life.Health;
            if (health.Total <= 0 || health.Current <= 0) continue;

            if (GameController.WorldToScreen(monster.PosNum) is not { } p) continue;
            if (p.X < 0 || p.Y < 0 || p.X > screen.X || p.Y > screen.Y) continue;

            using var scaled = Graphics.At(p);
            var colour = ColourFor(rarity);
            var bar = new RectangleF(p.X - width / 2, p.Y - 8, width, 5);
            Graphics.DrawBox(bar, Color.FromArgb(200, 20, 20, 20));
            Graphics.DrawBox(new RectangleF(bar.X, bar.Y, width * health.Fraction, bar.Height), colour);
            Graphics.DrawFrame(bar, rarity is Rarity.Rare or Rarity.Unique ? colour : Color.FromArgb(220, 0, 0, 0));
            if (rarity is Rarity.Rare or Rarity.Unique)
                Graphics.DrawFrame(new RectangleF(bar.X - 1, bar.Y - 1, bar.Width + 2, bar.Height + 2), Color.FromArgb(200, 0, 0, 0));
            if (Settings.ShowName.Value)
                Graphics.DrawText(ShortName(monster.Path), new Vector2(bar.X, bar.Y - 16), colour);
        }
    }

    private bool Wanted(Rarity r) => r switch
    {
        Rarity.Magic => Settings.ShowMagic.Value,
        Rarity.Rare => Settings.ShowRare.Value,
        Rarity.Unique => Settings.ShowUnique.Value,
        _ => Settings.ShowNormal.Value,
    };

    private static Color ColourFor(Rarity r) => r switch
    {
        Rarity.Magic => Color.FromArgb(255, 110, 130, 255),
        Rarity.Rare => Color.FromArgb(255, 255, 220, 90),
        Rarity.Unique => Color.FromArgb(255, 255, 140, 40),
        _ => Color.FromArgb(255, 220, 220, 220),
    };

    // "Metadata/Monsters/Skeletons/RetchSkeletonOneHandSword@3" -> "RetchSkeletonOneHandSword"
    private static string ShortName(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        var at = name.IndexOf('@');
        return at > 0 ? name[..at] : name;
    }
}
