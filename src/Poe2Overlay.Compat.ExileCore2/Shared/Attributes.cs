namespace ExileCore2.Shared.Attributes;

/// <summary>
/// Overrides the menu label and tooltip for a setting property. Inherits from Core's MenuAttribute so SettingsUi
/// reads it automatically.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class MenuAttribute : Poe2Overlay.Core.Api.MenuAttribute
{
    public MenuAttribute(string name, string? tooltip = null) : base(name, tooltip) { }
}

/// <summary>
/// Marks a nested settings class (or property holding one) as a collapsible submenu in SettingsUi.
/// Inherits from Core's SubmenuAttribute so SettingsUi and SettingsStore handle it automatically.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property)]
public sealed class SubmenuAttribute : Poe2Overlay.Core.Api.SubmenuAttribute
{
}

/// <summary>
/// Controls whether a setting is shown based on another bool property/method or ToggleNode.
/// Inherits from Core's ConditionalDisplayAttribute so SettingsUi evaluates it automatically.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ConditionalDisplayAttribute : Poe2Overlay.Core.Api.ConditionalDisplayAttribute
{
    public ConditionalDisplayAttribute(string conditionMethodName, bool comparisonValue = true)
        : base(conditionMethodName, comparisonValue)
    {
    }
}
