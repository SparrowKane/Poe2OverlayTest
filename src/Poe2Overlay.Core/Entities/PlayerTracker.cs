using Poe2Overlay.Core.Game;

namespace Poe2Overlay.Core.Entities;

/// <summary>
/// Keeps the local player's vitals up to date. Each tick it follows the game's own pointer chain
/// (see <see cref="GameReader"/>), which is a handful of reads: no memory scanning is involved.
/// </summary>
public sealed class PlayerTracker
{
    private readonly GameReader _game;
    private readonly Action<string> _log;
    private volatile EntityInfo? _current;
    private string _lastLoggedStatus = "";

    public PlayerTracker(GameReader game, Action<string> log)
    {
        _game = game;
        _log = log;
    }

    public EntityInfo? Current => _current;

    /// <summary>True while the player is not available yet (loading, menus, or an offset problem).</summary>
    public bool IsScanning => _current is null;

    /// <summary>Why the player is not available, or "ok".</summary>
    public string Status => _game.Status;

    /// <summary>Call about once per tick.</summary>
    public void Update()
    {
        _current = _game.ReadLocalPlayerInfo();

        // Log status changes once instead of every tick.
        var status = _game.Status;
        if (status != _lastLoggedStatus)
        {
            _lastLoggedStatus = status;
            _log(_current is null ? $"[player] waiting: {status}" : $"[player] tracking {_current.Name} (level {_current.Level}) at 0x{_current.Address:X}");
        }
    }
}
