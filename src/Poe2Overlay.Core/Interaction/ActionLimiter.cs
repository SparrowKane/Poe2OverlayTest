namespace Poe2Overlay.Core.Interaction;

public enum KickCause { Unknown, Owner, Plugins }

/// <summary>Who caused a kick, with the counts from the busiest second before it.</summary>
public readonly record struct KickDiagnosis(KickCause Cause, int OwnerActions, int PluginActions);

/// <summary>
/// Counts every interaction with the game within any one second. The owner's presses are always counted and are only
/// refused during a temporary limit; plugins get what is left. Times are in milliseconds (Environment.TickCount64).
/// </summary>
public sealed class ActionLimiter
{
    private const long WindowMs = 1000;
    private const long HistoryMs = 30_000;
    private const long LookBackMs = 5000;

    private readonly object _gate = new();
    private readonly List<(long At, bool Plugin)> _history = new();
    private long _temporaryUntil;

    /// <summary>All interactions allowed within one second.</summary>
    public int Limit { get; set; } = 10;
    /// <summary>Part of the limit that plugins never use, so a press that follows their actions still fits.</summary>
    public int Reserve { get; set; } = 2;
    /// <summary>The owner's presses allowed within one second while the temporary limit is on.</summary>
    public int TemporaryLimit { get; set; } = 5;

    public long TemporaryMsLeft(long now) { lock (_gate) return Math.Max(0, _temporaryUntil - now); }
    public void StartTemporaryLimit(long now, long durationMs) { lock (_gate) _temporaryUntil = now + durationMs; }
    public void EndTemporaryLimit() { lock (_gate) _temporaryUntil = 0; }

    public bool TryOwnerAction(long now)
    {
        lock (_gate)
        {
            if (now < _temporaryUntil && Count(now, plugin: false) >= TemporaryLimit) return false;
            Add(now, false);
            return true;
        }
    }

    public bool TryPluginAction(long now)
    {
        lock (_gate)
        {
            var cap = (now < _temporaryUntil ? Math.Min(TemporaryLimit, Limit) : Limit) - Reserve;
            if (Count(now, plugin: false) + Count(now, plugin: true) >= cap) return false;
            Add(now, true);
            return true;
        }
    }

    /// <summary>
    /// Looks at the busiest second of the last five. Plugins are blamed when they made at least half of it, the owner
    /// otherwise, and nobody when nothing was counted.
    /// </summary>
    public KickDiagnosis Diagnose(long now)
    {
        lock (_gate)
        {
            var (owner, plugins) = (0, 0);
            foreach (var (at, _) in _history)
            {
                if (now - at > LookBackMs) continue;
                var (o, p) = (Count(at, plugin: false), Count(at, plugin: true));
                if (o + p > owner + plugins) (owner, plugins) = (o, p);
            }
            var cause = owner + plugins == 0 ? KickCause.Unknown : plugins >= owner ? KickCause.Plugins : KickCause.Owner;
            return new KickDiagnosis(cause, owner, plugins);
        }
    }

    // Actions of one kind in the second that ends at 'end'.
    private int Count(long end, bool plugin)
    {
        var count = 0;
        foreach (var (at, byPlugin) in _history)
            if (byPlugin == plugin && at <= end && end - at < WindowMs) count++;
        return count;
    }

    private void Add(long now, bool plugin)
    {
        _history.RemoveAll(e => now - e.At > HistoryMs);
        _history.Add((now, plugin));
    }
}
