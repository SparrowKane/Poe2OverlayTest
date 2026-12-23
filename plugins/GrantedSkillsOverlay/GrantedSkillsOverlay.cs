using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Game;

namespace GrantedSkillsOverlay;

public sealed class GrantedSkillsOverlaySettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(true);
    [Menu("Panel X")] public RangeNode<int> X { get; set; } = new(20, 0, 3840);
    [Menu("Panel Y")] public RangeNode<int> Y { get; set; } = new(420, 0, 2160);
    [Menu("Show both weapon sets", "Otherwise only the active set's weapons and levels are listed")]
    public ToggleNode ShowBothSets { get; set; } = new(false);
}

/// <summary>Lists the skills granted by the equipped items. Reads in Tick(): when the gear changes, and every two
/// seconds to catch level changes. A weapon swap is applied from its event; Render() only draws.</summary>
public sealed class GrantedSkillsOverlayPlugin : BaseSettingsPlugin<GrantedSkillsOverlaySettings>
{
    private const int RefreshIntervalMs = 2000;
    private const int FollowUpMs = 500; // the game may update skill levels just after the gear
    private const float RowHeight = 18f;
    private const float SkillColumn = 130f;
    private const uint TitleColor = 0xFFFFFFFF;
    private const uint TextColor = 0xFFE0E0E0;

    private volatile IReadOnlyList<EquippedGrantedSkill> _skills = Array.Empty<EquippedGrantedSkill>();
    private long _nextRefresh;
    private bool _gearChanged;
    private volatile int _activeSet; // 1 or 2; 0 when unknown, which lists both sets

    public override string PluginName => "Granted skills";

    public override bool Initialise()
    {
        GameController.GearChanged += OnGearChanged;
        GameController.WeaponSetChanged += OnWeaponSetChanged;
        return true;
    }

    public override void OnClose()
    {
        GameController.GearChanged -= OnGearChanged;
        GameController.WeaponSetChanged -= OnWeaponSetChanged;
    }

    private void OnGearChanged(GearChange change) => _gearChanged = true;
    private void OnWeaponSetChanged(int set) => _activeSet = set;

    public override void AreaChange(int areaChangeCount) => _nextRefresh = 0;

    public override void Tick()
    {
        if (!GameController.IsInGame)
        {
            _skills = Array.Empty<EquippedGrantedSkill>();
            _nextRefresh = 0;
            return;
        }

        var now = Environment.TickCount64;
        if (!_gearChanged && now < _nextRefresh) return;
        _nextRefresh = now + (_gearChanged ? FollowUpMs : RefreshIntervalMs);
        _gearChanged = false;

        // Events only report changes, so the current set is also read here.
        _activeSet = GameController.GetActiveWeaponSet() ?? 0;
        _skills = GameController.GetEquippedGrantedSkills();
    }

    public override void Render()
    {
        var skills = _skills;
        if (skills.Count == 0) return;

        float x = Settings.X.Value;
        float y = Settings.Y.Value;
        using var hud = Graphics.Hud(new(Settings.X.Value, Settings.Y.Value));
        Graphics.DrawText("Granted skills", x, y, TitleColor);

        var activeSet = Settings.ShowBothSets.Value ? 0 : _activeSet;
        foreach (var entry in skills)
        {
            var skill = entry.Skill;
            if (activeSet != 0)
            {
                if (WeaponSetOf(entry.Slot) is { } itemSet && itemSet != activeSet) continue;
                skill = skill with { Levels = skill.Levels.Where(l => l.WeaponSet == activeSet).ToArray() };
            }

            y += RowHeight;
            Graphics.DrawText(SlotName(entry.Slot), x, y, TextColor);
            Graphics.DrawText(skill.ToString(), x + SkillColumn, y, TextColor);
        }
    }

    private static int? WeaponSetOf(InventoryId slot) => slot switch
    {
        InventoryId.Weapon or InventoryId.Offhand => 1,
        InventoryId.WeaponSwap or InventoryId.OffhandSwap => 2,
        _ => null,
    };

    private static string SlotName(InventoryId slot) => slot switch
    {
        InventoryId.BodyArmour => "Body armour",
        InventoryId.Offhand => "Off-hand",
        InventoryId.WeaponSwap => "Swap weapon",
        InventoryId.OffhandSwap => "Swap off-hand",
        _ => slot.ToString(),
    };
}
