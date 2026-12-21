using System.Numerics;

namespace Poe2Overlay.Core.Entities;

/// <summary>
/// Immutable copy of one awake entity, taken on the tick thread (see GameController.Entities). Component addresses are
/// only valid until the game frees the entity, so read through them right away or re-read via GameReader.
/// </summary>
public sealed record EntitySnapshot(
    nint Address,
    uint Id,
    string Path,
    bool IsValid,
    Vector3? Position,
    IReadOnlyDictionary<string, nint> Components,
    float TerrainHeight = 0f)
{
    /// <summary>Same X/Y as <see cref="Position"/> but at ground height (Position.Z is where the health bar sits).</summary>
    public Vector3? GroundPosition => Position is { } p ? new Vector3(p.X, p.Y, TerrainHeight) : null;

    public bool Has(string componentName) => Components.ContainsKey(componentName);
    public bool TryGetComponent(string componentName, out nint address) => Components.TryGetValue(componentName, out address);
}
