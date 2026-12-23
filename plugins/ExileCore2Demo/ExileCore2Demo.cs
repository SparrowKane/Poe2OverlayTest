using System.Drawing;
using System.Numerics;
using ExileCore2;
using ExileCore2.PoEMemory.Components;
using ExileCore2.PoEMemory.MemoryObjects;
using ExileCore2.Shared.Attributes;
using ExileCore2.Shared.Enums;
using ExileCore2.Shared.Interfaces;
using ExileCore2.Shared.Nodes;
using Keys = Poe2Overlay.Core.Api.Keys;

namespace ExileCore2Demo;

// Written the way an ExileCore2 plugin is written: ExileCore2.* namespaces, BaseSettingsPlugin, ISettings,
// [Menu] attributes, HotkeyNode, AreaChange(AreaInstance), EntityAdded/EntityRemoved(Entity), and typed GetComponent<T>().
// Serves as both the check that the compatibility layer works and a template for porting ExileCore2 plugins.
public class ExileCore2DemoSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new ToggleNode(false);

    [Menu("Show panel", "Also switched by the toggle overlay key.")]
    public ToggleNode PanelVisible { get; set; } = new ToggleNode(true);

    [Menu("Toggle overlay key", "Optional hotkey to hide or show the demo panel without disabling the plugin.")]
    public HotkeyNode TogglePanelKey { get; set; } = new HotkeyNode(Keys.None);

    [Menu("Show monster count", "Display alive monsters seen in the current area.")]
    public ToggleNode ShowMonsterCount { get; set; } = new ToggleNode(true);

    [Menu("Show rarity breakdown", "Count magic, rare, and unique monsters via ObjectMagicProperties.")]
    public ToggleNode ShowRarityBreakdown { get; set; } = new ToggleNode(true);

    [Menu("Show player vitals", "Read local player HP, mana, and energy shield via Life component.")]
    public ToggleNode ShowPlayerVitals { get; set; } = new ToggleNode(true);

    [Menu("Offset from top", "Vertical position in pixels.")]
    public RangeNode<float> OffsetFromTop { get; set; } = new RangeNode<float>(60f, 0f, 1080f);

    [Menu("Offset from left", "Horizontal position in pixels.")]
    public RangeNode<float> OffsetFromLeft { get; set; } = new RangeNode<float>(20f, 0f, 1920f);

    [Menu("Text color")]
    public ColorNode TextColor { get; set; } = new ColorNode(Color.White);

    [Menu("Background color")]
    public ColorNode BackgroundColor { get; set; } = new ColorNode(Color.FromArgb(180, 18, 18, 22));
}

public class ExileCore2Demo : BaseSettingsPlugin<ExileCore2DemoSettings>
{
    private readonly Dictionary<Entity, MonsterRarity> _aliveMonsters = new();
    private int _areaLevel;
    private uint _areaHash;
    private string _areaName = "";
    private bool _areaValid;
    private bool _loaded;
    private volatile string _vitalsLine = "";
    private volatile string _summaryLine = "";
    private volatile string _rarityLine = "";

    public override void OnLoad()
    {
        _loaded = true;
        LogMessage("ExileCore2Demo loaded.");
    }

    public override bool Initialise() => true;

    public override void AreaChange(AreaInstance area)
    {
        _areaValid = area.IsValid;
        _areaLevel = area.RealLevel;
        _areaHash = area.AreaHash;
        _areaName = area.Area.IsKnown ? area.Area.Name : "";
        _aliveMonsters.Clear(); // the old area's entities are dropped without EntityRemoved
        UpdateSummaryLines();
    }

    public override void EntityAdded(Entity entity)
    {
        if (entity.Type != EntityType.Monster || !entity.IsAlive) return;
        var rarity = entity.GetComponent<ObjectMagicProperties>()?.Rarity ?? entity.Rarity;
        _aliveMonsters[entity] = rarity;
        UpdateSummaryLines();
    }

    public override void EntityRemoved(Entity entity)
    {
        if (_aliveMonsters.Remove(entity))
            UpdateSummaryLines();
    }

    public override void Tick()
    {
        if (!_loaded) return;

        if (Settings.TogglePanelKey.Value != Keys.None && Settings.TogglePanelKey.PressedOnce())
            Settings.PanelVisible.Value = !Settings.PanelVisible.Value;

        if (Settings.ShowPlayerVitals && LocalPlayer is { } player && player.TryGetComponent<Life>(out var life))
        {
            _vitalsLine = life.MaxES > 0
                ? $"HP {life.CurHP}/{life.MaxHP} | ES {life.CurES}/{life.MaxES} | Mana {life.CurMana}/{life.MaxMana}"
                : $"HP {life.CurHP}/{life.MaxHP} | Mana {life.CurMana}/{life.MaxMana}";
        }
        else
        {
            _vitalsLine = "";
        }

        UpdateSummaryLines();
    }

    public override void Render()
    {
        if (!_loaded || !Settings.PanelVisible) return;

        var lines = new List<string>(3) { _summaryLine };
        if (Settings.ShowRarityBreakdown && _rarityLine.Length > 0) lines.Add(_rarityLine);
        if (Settings.ShowPlayerVitals && _vitalsLine.Length > 0) lines.Add(_vitalsLine);

        const float padX = 8f;
        const float padY = 6f;
        const float lineGap = 2f;

        var origin = new Vector2(Settings.OffsetFromLeft, Settings.OffsetFromTop);
        // Before measuring: inside the scope, text sizes are in the same units as the box.
        using var hud = Graphics.Core.Hud(origin);

        float maxWidth = 0f;
        float totalHeight = padY * 2f;
        var sizes = new Vector2[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            sizes[i] = Graphics.MeasureText(lines[i]);
            if (sizes[i].X > maxWidth) maxWidth = sizes[i].X;
            totalHeight += sizes[i].Y + (i > 0 ? lineGap : 0f);
        }

        var panel = new RectangleF(origin.X, origin.Y, maxWidth + padX * 2f, totalHeight);
        Graphics.DrawBox(panel, Settings.BackgroundColor);
        Graphics.DrawFrame(panel, Color.FromArgb(140, 200, 200, 210), 1);

        var y = origin.Y + padY;
        for (var i = 0; i < lines.Count; i++)
        {
            Graphics.DrawText(lines[i], new Vector2(origin.X + padX, y), Settings.TextColor);
            y += sizes[i].Y + lineGap;
        }
    }

    private void UpdateSummaryLines()
    {
        var areaText = !_areaValid
            ? "Area: loading"
            : _areaName.Length > 0
                ? $"{_areaName} (lvl {_areaLevel}, #{_areaHash:X8})"
                : $"Area lvl {_areaLevel} (#{_areaHash:X8})";
        _summaryLine = Settings.ShowMonsterCount
            ? $"{areaText}  |  {_aliveMonsters.Count} monsters seen"
            : areaText;

        if (!Settings.ShowRarityBreakdown || _aliveMonsters.Count == 0)
        {
            _rarityLine = "";
            return;
        }

        int magic = 0, rare = 0, unique = 0;
        foreach (var rarity in _aliveMonsters.Values)
        {
            switch (rarity)
            {
                case MonsterRarity.Magic: magic++; break;
                case MonsterRarity.Rare: rare++; break;
                case MonsterRarity.Unique: unique++; break;
            }
        }
        _rarityLine = $"Magic {magic}  |  Rare {rare}  |  Unique {unique}";
    }
}
