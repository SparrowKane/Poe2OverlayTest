using System.Numerics;
using System.Text;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Entities.Components;

namespace EntityBuffLog;

public sealed class EntityBuffLogSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(true);
    [Menu("Log hovered entity", "Log the effects on whatever the mouse is over")]
    public ToggleNode LogHovered { get; set; } = new(true);
    [Menu("Log nearby monsters", "Log the effects on monsters close to you, so nothing has to be hovered")]
    public ToggleNode LogNearby { get; set; } = new(true);
    [Menu("Nearby range", "World units around the player")]
    public RangeNode<int> NearbyRange { get; set; } = new(800, 100, 3000);
    [Menu("Dump hotkey", "Press in game to write the hovered entity's buffs and stats to data/EntityDump.txt")]
    public HotkeyNode DumpKey { get; set; } = new(Keys.F10);
    [Menu("Show status text")]
    public ToggleNode ShowStatus { get; set; } = new(true);
    public RangeNode<int> StatusX { get; set; } = new(20, 0, 3840);
    public RangeNode<int> StatusY { get; set; } = new(260, 0, 2160);
}

/// <summary>
/// Diagnostic logger, read-only like the rest. While you play it records every buff/debuff it sees on hovered or nearby
/// monsters to data/EntityBuffs.txt, once per (effect, monster type), so you never need to leave the game to run a
/// console command. The dump hotkey writes the hovered entity's full buffs and stats to data/EntityDump.txt.
/// </summary>
public sealed class EntityBuffLogPlugin : BaseSettingsPlugin<EntityBuffLogSettings>
{
    private const string Header = "time\teffect\tbuffType\tduration\tstacks\tsource\tmonster\trarity\thovered";
    private const int ScanIntervalMs = 250;

    private readonly HashSet<string> _seen = new();
    private string _logPath = "", _dumpPath = "";
    private long _nextScan;
    private volatile bool _dumpRequested;
    private int _newThisSession;
    private string _lastNew = "";

    public override string PluginName => "Entity buff log";

    public override bool Initialise()
    {
        _logPath = Path.Combine(GameController.DataDirectory, "EntityBuffs.txt");
        _dumpPath = Path.Combine(GameController.DataDirectory, "EntityDump.txt");
        try
        {
            if (File.Exists(_logPath))
                foreach (var line in File.ReadLines(_logPath).Skip(1))
                {
                    var c = line.Split('\t');
                    if (c.Length > 6) _seen.Add(Key(c[1], c[6]));
                }
        }
        catch (Exception ex) { GameController.Log($"[entitybufflog] could not read {_logPath}: {ex.Message}"); }
        return true;
    }

    public override void Render()
    {
        if (Settings.DumpKey.PressedOnce()) _dumpRequested = true;
        if (!Settings.ShowStatus.Value) return;
        using var hud = Graphics.Hud(new(Settings.StatusX.Value, Settings.StatusY.Value));
        var text = $"Buff log: {_newThisSession} new" + (_lastNew.Length > 0 ? $" (last: {_lastNew})" : "") + $"   [{Settings.DumpKey.Value}] dump hovered";
        Graphics.DrawText(text, new Vector2(Settings.StatusX.Value, Settings.StatusY.Value), 0xFFB0B0B0);
    }

    public override void Tick()
    {
        var player = GameController.Player;
        if (player is null) return;

        var hovered = GameController.HoveredEntity is { } h ? GameController.EntityList.FirstOrDefault(e => e.Address == h.Address) : null;
        if (_dumpRequested)
        {
            _dumpRequested = false;
            Dump(hovered);
        }

        var now = Environment.TickCount64;
        if (now < _nextScan) return;
        _nextScan = now + ScanIntervalMs;

        if (Settings.LogHovered.Value && hovered is not null && hovered.Address != player.Address)
            Scan(hovered, player, isHovered: true);

        if (Settings.LogNearby.Value)
        {
            var range = (float)Settings.NearbyRange.Value;
            foreach (var monster in GameController.EntityList)
                if (monster.Kind == EntityKind.Monster && monster.IsValid && monster.DistanceTo(player) <= range)
                    Scan(monster, player, isHovered: ReferenceEquals(monster, hovered));
        }
    }

    private void Scan(Entity entity, Entity player, bool isHovered)
    {
        var buffs = entity.GetComponent<Buffs>();
        if (buffs is null) return;

        List<string>? fresh = null;
        var monster = CleanPath(entity.Path);
        foreach (var effect in buffs.StatusEffects)
        {
            if (!_seen.Add(Key(effect.Name, monster))) continue;
            var source = effect.SourceEntityId == 0 ? "Unknown" : effect.SourceEntityId == player.Id ? "Player" : "Other";
            (fresh ??= new()).Add(string.Join('\t', DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), effect.Name, effect.BuffType,
                effect.IsPermanent ? "permanent" : "timed", effect.Stacks, source, monster, entity.Rarity, isHovered ? "yes" : "no"));
            _lastNew = effect.Name;
        }
        if (fresh is null) return;

        _newThisSession += fresh.Count;
        try
        {
            if (!File.Exists(_logPath)) File.AppendAllLines(_logPath, new[] { Header });
            File.AppendAllLines(_logPath, fresh);
        }
        catch (Exception ex) { GameController.Log($"[entitybufflog] could not write {_logPath}: {ex.Message}"); }
    }

    private void Dump(Entity? entity)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss}  {entity?.Path ?? "(nothing hovered)"}");
        if (entity is not null)
        {
            sb.AppendLine($"address 0x{entity.Address:X}  id {entity.Id}  kind {entity.Kind}  rarity {entity.Rarity}");
            if (entity.GetComponent<Life>() is { } life)
                sb.AppendLine($"life {life.Health.Current}/{life.Health.Total}  mana {life.Mana.Current}/{life.Mana.Total}  es {life.EnergyShield.Current}/{life.EnergyShield.Total}");
            if (entity.GetComponent<Buffs>() is { } buffs)
            {
                var list = buffs.StatusEffects;
                sb.AppendLine($"buffs ({list.Count}):");
                foreach (var b in list)
                    sb.AppendLine($"  {b.Name}\ttype {b.BuffType}\tleft {b.TimeLeft:0.0}\ttotal {b.TotalTime:0.0}\tx{b.Stacks}\tstage {b.RawStage}\tsource {b.SourceEntityId}");
            }
            else sb.AppendLine("no Buffs component");
            if (entity.GetComponent<Stats>() is { } stats)
            {
                var byItems = stats.StatsChangedByItems;
                var byBuffs = stats.StatsChangedByBuffsAndActions;
                sb.AppendLine($"stats: {byItems.Count} from items, {byBuffs.Count} from buffs/actions");
                foreach (var (label, list) in new[] { ("items", byItems), ("buffs/actions", byBuffs) })
                    foreach (var (key, value) in list)
                        sb.AppendLine($"  [{label}] {key}\t{value}\t{StatNames.NameOf(key)}");
            }
            else sb.AppendLine("no Stats component");
        }
        try { File.AppendAllText(_dumpPath, sb.ToString() + Environment.NewLine); GameController.Log($"[entitybufflog] dump written to {_dumpPath}"); }
        catch (Exception ex) { GameController.Log($"[entitybufflog] could not write {_dumpPath}: {ex.Message}"); }
    }

    private static string Key(string effect, string monster) => effect + "|" + monster;

    // "Metadata/Monsters/Skeletons/RetchSkeletonOneHandSword@3" -> "Metadata/Monsters/Skeletons/RetchSkeletonOneHandSword"
    private static string CleanPath(string path)
    {
        var at = path.IndexOf('@');
        return at > 0 ? path[..at] : path;
    }
}
