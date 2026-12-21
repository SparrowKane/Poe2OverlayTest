using System.Drawing;
using System.Text.Json;

namespace Poe2Overlay.Core.Api;

/// <summary>Anything the settings menu can draw and the settings file can store.</summary>
public interface ISettingNode
{
    /// <summary>False for nodes that hold no value (buttons).</summary>
    bool Persist { get; }
    void ReadJson(JsonElement element);
    object? ToJsonValue();
}

/// <summary>
/// Every plugin settings class implements this (same shape as ExileCore's ISettings). Not required by BaseSettingsPlugin:
/// any settings class with a public ToggleNode property called Enable (this or a derived node type) works, which is what lets
/// the ExileCore2 compatibility layer use its own ISettings.
/// </summary>
public interface ISettings
{
    ToggleNode Enable { get; set; }
}

public abstract class SettingNode<T> : ISettingNode
{
    private T _value;
    protected SettingNode(T value) => _value = value;

    public event Action<T>? OnValueChanged;

    public virtual T Value
    {
        get => _value;
        set
        {
            if (EqualityComparer<T>.Default.Equals(_value, value)) return;
            _value = value;
            OnValueChanged?.Invoke(value);
        }
    }

    public virtual bool Persist => true;
    public virtual void ReadJson(JsonElement element) => Value = element.Deserialize<T>()!;
    public virtual object? ToJsonValue() => _value;
}

public class ToggleNode : SettingNode<bool>
{
    public ToggleNode(bool value = false) : base(value) { }
    public static implicit operator bool(ToggleNode node) => node.Value;
}

public class RangeNode<T> : SettingNode<T> where T : struct, IComparable<T>
{
    public T Min { get; set; }
    public T Max { get; set; }

    public RangeNode(T value, T min, T max) : base(value) { Min = min; Max = max; }

    public override T Value
    {
        get => base.Value;
        set => base.Value = value.CompareTo(Min) < 0 ? Min : value.CompareTo(Max) > 0 ? Max : value;
    }

    public static implicit operator T(RangeNode<T> node) => node.Value;
}

public class ColorNode : SettingNode<Color>
{
    public ColorNode(Color value) : base(value) { }
    /// <summary>0xAARRGGBB, the format <see cref="Graphics"/> and the canvas use.</summary>
    public uint Argb => unchecked((uint)Value.ToArgb());
    public override object? ToJsonValue() => Argb;
    public override void ReadJson(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var v))
            Value = Color.FromArgb(unchecked((int)v));
    }
    public static implicit operator Color(ColorNode node) => node.Value;
}

public class HotkeyNode : SettingNode<Keys>
{
    public HotkeyNode(Keys value = Keys.None) : base(value) { }
    public bool IsDown() => Input.IsKeyDown(Value);
    /// <summary>True only in the frame the key went down.</summary>
    public bool PressedOnce() => Input.IsKeyPressed(Value);
    public override object? ToJsonValue() => Value.ToString();
    public override void ReadJson(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String && Enum.TryParse<Keys>(element.GetString(), true, out var k)) Value = k;
        else if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var i)) Value = (Keys)i;
    }
}

public class TextNode : SettingNode<string>
{
    public TextNode(string value = "") : base(value) { }
    public static implicit operator string(TextNode node) => node.Value;
}

/// <summary>A drop-down. Fill <see cref="Values"/> at runtime; <see cref="SettingNode{T}.Value"/> is the chosen entry.</summary>
public class ListNode : SettingNode<string>
{
    public List<string> Values { get; set; } = new();
    public ListNode(string value = "") : base(value) { }
}

public class ButtonNode : ISettingNode
{
    public event Action? OnPressed;
    public void Press() => OnPressed?.Invoke();
    public bool Persist => false;
    public void ReadJson(JsonElement element) { }
    public object? ToJsonValue() => null;
}

/// <summary>Overrides the menu label and adds a tooltip: [Menu("Bar width", "Width in pixels")].</summary>
[AttributeUsage(AttributeTargets.Property)]
public class MenuAttribute : Attribute
{
    public string Name { get; }
    public string? Tooltip { get; }
    public MenuAttribute(string name, string? tooltip = null) { Name = name; Tooltip = tooltip; }
}

/// <summary>Marks a nested settings class (or property holding one) as a collapsible submenu in SettingsUi.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property)]
public class SubmenuAttribute : Attribute
{
    public bool CollapsedByDefault { get; set; }
    public string? EnableMethod { get; set; }
}

/// <summary>Shows a setting only when the named bool property, ToggleNode property, or parameterless bool method matches ComparisonValue.</summary>
[AttributeUsage(AttributeTargets.Property)]
public class ConditionalDisplayAttribute : Attribute
{
    public string ConditionMethodName { get; }
    public bool ComparisonValue { get; }

    public ConditionalDisplayAttribute(string conditionMethodName, bool comparisonValue = true)
    {
        ConditionMethodName = conditionMethodName;
        ComparisonValue = comparisonValue;
    }
}
