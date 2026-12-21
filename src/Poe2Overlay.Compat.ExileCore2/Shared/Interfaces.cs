using ExileCore2.Shared.Nodes;

namespace ExileCore2.Shared.Interfaces;

/// <summary>Every ExileCore2 settings class implements this.</summary>
public interface ISettings
{
    ToggleNode Enable { get; set; }
}
