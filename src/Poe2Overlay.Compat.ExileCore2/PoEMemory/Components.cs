using System.Numerics;
using ExileCore2.Shared.Enums;
using GameOffsets.Objects.Components;
using Poe2Overlay.Core.Game;
using CoreComponents = Poe2Overlay.Core.Entities.Components;
using CoreEntity = Poe2Overlay.Core.Entities.Entity;

namespace ExileCore2.PoEMemory.Components;

/// <summary>
/// Base class for ExileCore2-shaped component wrappers backed by Poe2Overlay.Core components.
/// Values are read live from the underlying Core component.
/// </summary>
public abstract class EntityComponent
{
    internal abstract bool Bind(CoreEntity core);
    public nint Address { get; protected set; }
}

/// <summary>Resource vital snapshot (life, mana, energy shield).</summary>
public readonly record struct Vital(int Current, int Total, int ReservedTotal)
{
    public int Max => Total;
    public int Unreserved => Total - ReservedTotal;
    public float Fraction => Total <= 0 ? 0f : Math.Clamp(Current / (float)Total, 0f, 1f);
    public int Percent => (int)Math.Round(Fraction * 100f);
    internal static Vital From(CoreComponents.Vital v) => new(v.Current, v.Total, v.ReservedTotal);
}

public sealed class Life : EntityComponent
{
    private CoreComponents.Life _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Life>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Life Core => _core;
    public Vital Health => Vital.From(_core.Health);
    public Vital Mana => Vital.From(_core.Mana);
    public Vital EnergyShield => Vital.From(_core.EnergyShield);

    public int CurHP => _core.Health.Current;
    public int MaxHP => _core.Health.Total;
    public int ReservedHP => _core.Health.ReservedTotal;
    // As in ExileCore2: life and mana are the share of what is not reserved; energy shield is the share of the total.
    private static float OfUnreserved(CoreComponents.Vital v) =>
        v.Total > v.ReservedTotal ? v.Current / (float)(v.Total - v.ReservedTotal) : 0f;

    public float HPPercentage => OfUnreserved(_core.Health);

    public int CurMana => _core.Mana.Current;
    public int MaxMana => _core.Mana.Total;
    public int ReservedMana => _core.Mana.ReservedTotal;
    public float ManaPercentage => OfUnreserved(_core.Mana);
    public float MPPercentage => OfUnreserved(_core.Mana);

    public int CurES => _core.EnergyShield.Current;
    public int MaxES => _core.EnergyShield.Total;
    public float ESPercentage => _core.EnergyShield.Fraction;
}

public sealed class Render : EntityComponent
{
    private CoreComponents.Render _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Render>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Render Core => _core;
    public Vector3 PosNum => _core.Pos;
    public Vector3 Pos => _core.Pos;
    public float TerrainHeight => _core.TerrainHeight;
}

public sealed class Positioned : EntityComponent
{
    private CoreComponents.Positioned _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Positioned>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Positioned Core => _core;
    public Vector2 GridPosNum => _core.GridPos;
    public Vector2 GridPos => _core.GridPos;
    public byte Reaction => _core.Reaction;
    public bool IsHostile => _core.IsHostile;
}

public sealed class Targetable : EntityComponent
{
    private CoreComponents.Targetable _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Targetable>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Targetable Core => _core;
    public bool isTargetable => _core.IsTargetable;
    public bool IsHighlightable => _core.IsHighlightable;
    public bool isTargeted => _core.IsTargetedByPlayer;
    public bool HiddenFromPlayer => _core.HiddenFromPlayer;
}

public sealed class Chest : EntityComponent
{
    private CoreComponents.Chest _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Chest>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Chest Core => _core;
    public bool IsOpened => _core.IsOpened;
}

public sealed class ObjectMagicProperties : EntityComponent
{
    private CoreComponents.ObjectMagicProperties _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.ObjectMagicProperties>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.ObjectMagicProperties Core => _core;
    public MonsterRarity Rarity => MonsterRarityMap.From(_core.Rarity);
    public IReadOnlyList<CoreComponents.ItemMod> ImplicitMods => _core.ImplicitMods;
    public IReadOnlyList<CoreComponents.ItemMod> ExplicitMods => _core.ExplicitMods;
    public IReadOnlyList<CoreComponents.ItemMod> EnchantMods => _core.EnchantMods;
    public IReadOnlyList<CoreComponents.ItemMod> HellscapeMods => _core.HellscapeMods;
    public IReadOnlyList<CoreComponents.ItemMod> CrucibleMods => _core.CrucibleMods;
    public IReadOnlyList<CoreComponents.ItemMod> AllMods => _core.AllMods;
    public IReadOnlyList<CoreComponents.ItemMod> GetMods(CoreComponents.ModCategory category) => _core.GetMods(category);
}

public sealed class Mods : EntityComponent
{
    private CoreComponents.Mods _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Mods>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Mods Core => _core;
    public MonsterRarity ItemRarity => MonsterRarityMap.From(_core.Rarity);
    public IReadOnlyList<CoreComponents.ItemMod> ImplicitMods => _core.ImplicitMods;
    public IReadOnlyList<CoreComponents.ItemMod> ExplicitMods => _core.ExplicitMods;
    public IReadOnlyList<CoreComponents.ItemMod> EnchantMods => _core.EnchantMods;
    public IReadOnlyList<CoreComponents.ItemMod> EnchantedMods => _core.EnchantMods;
    public IReadOnlyList<CoreComponents.ItemMod> HellscapeMods => _core.HellscapeMods;
    public IReadOnlyList<CoreComponents.ItemMod> CrucibleMods => _core.CrucibleMods;
    public IReadOnlyList<CoreComponents.ItemMod> ItemMods => _core.AllMods;
    public IReadOnlyList<CoreComponents.ItemMod> AllMods => _core.AllMods;
    public IReadOnlyList<CoreComponents.ItemMod> GetMods(CoreComponents.ModCategory category) => _core.GetMods(category);
}

public sealed class Player : EntityComponent
{
    private CoreComponents.Player _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Player>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Player Core => _core;
    public string PlayerName => _core.Name;
    public uint XP => _core.Experience;
    public int Level => _core.Level;
}

public sealed class Base : EntityComponent
{
    private CoreComponents.Base _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Base>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Base Core => _core;
    public string Name => _core.Name;
    public string DisplayName => _core.DisplayName;
    public string MetadataId => _core.MetadataId;
    public CoreComponents.BaseItemTypeInfo? BaseItemType => _core.BaseItemType;
    public RePoEBaseItem? RePoEItem => _core.RePoEItem;
}

public sealed class WorldItem : EntityComponent
{
    private CoreComponents.WorldItem _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.WorldItem>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.WorldItem Core => _core;
    public nint ItemEntityAddress => _core.ItemEntityAddress;
}

public sealed class Stack : EntityComponent
{
    private CoreComponents.Stack _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Stack>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Stack Core => _core;
    public int Size => _core.Size;
    public int MaxStackSize => _core.MaxStackSize;
    public int MaxStackSizeInCurrencyTab => _core.MaxStackSizeInCurrencyTab;
}

public sealed class Charges : EntityComponent
{
    private CoreComponents.Charges _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Charges>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Charges Core => _core;
    public int NumCharges => _core.NumCharges;
    public int ChargesPerUse => _core.ChargesPerUse;
}

public sealed class Shrine : EntityComponent
{
    private CoreComponents.Shrine _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Shrine>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Shrine Core => _core;
    public bool IsAvailable => _core.IsAvailable;
    public bool IsUsed => _core.IsUsed;
}

public sealed class RenderItem : EntityComponent
{
    private CoreComponents.RenderItem _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.RenderItem>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.RenderItem Core => _core;
    public string ResourcePath => _core.ResourcePath;
}

public sealed class StateMachine : EntityComponent
{
    private CoreComponents.StateMachine _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.StateMachine>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.StateMachine Core => _core;
    public int StateCount => _core.StateCount;
    public IReadOnlyList<long> RawStates => _core.RawStates;
}

public sealed class Actor : EntityComponent
{
    private CoreComponents.Actor _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Actor>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Actor Core => _core;
    public int AnimationId => _core.AnimationId;
    public int ActiveSkillCount => _core.ActiveSkillCount;
    public int CooldownCount => _core.CooldownCount;
    public IReadOnlyList<CoreComponents.ActiveSkillInfo> ActiveSkills => _core.ActiveSkills;
    public IReadOnlyList<CoreComponents.SkillCooldownInfo> Cooldowns => _core.Cooldowns;
    public CoreComponents.SkillCooldownInfo? GetCooldown(CoreComponents.ActiveSkillInfo skill) => _core.GetCooldown(skill);
    public CoreComponents.SkillCooldownInfo? GetCooldown(int activeSkillsDatId) => _core.GetCooldown(activeSkillsDatId);
    public CoreComponents.ActiveSkillInfo? GetSkill(string skillIdOrName) => _core.GetSkill(skillIdOrName);
    public IReadOnlyList<DeployedEntityStructure> DeployedEntities => _core.DeployedEntities;
}

public sealed class Transitionable : EntityComponent
{
    private CoreComponents.Transitionable _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Transitionable>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Transitionable Core => _core;
    public short Flag1 => _core.Flag1;
}

public sealed class TriggerableBlockage : EntityComponent
{
    private CoreComponents.TriggerableBlockage _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.TriggerableBlockage>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.TriggerableBlockage Core => _core;
    public bool IsClosed => _core.IsClosed;
}

public sealed class Monolith : EntityComponent
{
    private CoreComponents.Monolith _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Monolith>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Monolith Core => _core;
    public int EssenceCount => _core.EssenceCount;
    public IReadOnlyList<string> EssenceNames => _core.EssenceNames;
}

public sealed class Buffs : EntityComponent
{
    private CoreComponents.Buffs _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Buffs>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Buffs Core => _core;
    public IReadOnlyList<CoreComponents.StatusEffect> BuffsList => _core.StatusEffects;
    public CoreComponents.StatusEffect? GetBuff(string name) => _core.GetBuff(name);
    public bool HasBuff(string name) => _core.HasBuff(name);
    public bool TryGetBuff(string name, out CoreComponents.StatusEffect buff)
    {
        buff = _core.GetBuff(name)!;
        return buff is not null;
    }
}

public sealed class Stats : EntityComponent
{
    private CoreComponents.Stats _core = null!;

    internal override bool Bind(CoreEntity core)
    {
        if (core.GetComponent<CoreComponents.Stats>() is not { } c) return false;
        _core = c;
        Address = c.Address;
        return true;
    }

    public CoreComponents.Stats Core => _core;
    public IReadOnlyDictionary<int, int> StatDictionary => _core.AllStats;
    public IReadOnlyDictionary<int, int> StatsChangedByItems => _core.StatsChangedByItems;
    public IReadOnlyDictionary<int, int> StatsChangedByBuffsAndActions => _core.StatsChangedByBuffsAndActions;
    public int CurrentWeaponIndex => _core.CurrentWeaponIndex;
    public int ActiveWeaponSetIndex => _core.CurrentWeaponIndex;
    public bool IsShapeshifted => _core.IsShapeshifted;
    public int GetValue(int key) => _core.GetValue(key);
    public int GetValue(string statId) => _core.GetValue(statId);
    public IReadOnlyDictionary<string, int> GetNamedStats() => _core.GetNamedStats();
}
