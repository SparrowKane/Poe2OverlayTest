namespace Poe2Overlay.Core.Entities;

/// <summary>
/// A snapshot of one game entity: its identity plus the address of each component, keyed by component name
/// (for example "Life", "Player", "Render"). Component addresses are looked up lazily by the caller.
/// </summary>
public sealed class EntityView
{
    public required nint Address { get; init; }
    public required uint Id { get; init; }
    /// <summary>False when the game has flagged the entity as invalid (about to be removed).</summary>
    public required bool IsValid { get; init; }
    /// <summary>Metadata path, for example "Metadata/Characters/..."; empty if it could not be read.</summary>
    public required string Path { get; init; }
    public required IReadOnlyDictionary<string, nint> Components { get; init; }

    public bool TryGetComponent(string name, out nint address) => Components.TryGetValue(name, out address);
}
