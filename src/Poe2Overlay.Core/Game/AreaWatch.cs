namespace Poe2Overlay.Core.Game;

/// <summary>
/// Decides when a new area has arrived. The game's counter alone is not enough: after a character change it can move
/// while no area can be read yet, and not move again once the character is in. A change is therefore only reported
/// when the area can be read, and also when its address or hash differs from the last one reported.
/// </summary>
public sealed class AreaWatch
{
    private (int Counter, nint Area, uint Hash)? _last;

    /// <summary>True when a new area is ready. Pass 0 as <paramref name="area"/> while there is none.</summary>
    public bool Update(int counter, nint area, uint hash)
    {
        if (area == 0 || _last == (counter, area, hash)) return false;
        _last = (counter, area, hash);
        return true;
    }
}
