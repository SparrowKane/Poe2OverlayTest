using System.Diagnostics;
using System.Globalization;

namespace Poe2Overlay.Core.Diagnostics;

/// <summary>Last, average and peak of one repeated timing. Added to on one thread and read or reset from others.</summary>
public sealed class TimingStat
{
    private readonly object _gate = new();
    private double _last, _max, _total;
    private long _count;
    private double? _previousMax;

    /// <summary>The longest time shown; the timings start again when it is reached.</summary>
    public static readonly TimeSpan Limit = new(999, 59, 59);

    public static bool Expired(TimeSpan time) => time >= Limit;

    public void Add(double ms)
    {
        lock (_gate)
        {
            _last = ms;
            _total += ms;
            _count++;
            if (ms > _max) _max = ms;
        }
    }

    /// <summary>Starts the average and the peak again; the last reading and the old peak are kept.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            if (_count > 0) _previousMax = _max; // nothing timed since the last reset: keep the earlier one
            _max = 0;
            _total = 0;
            _count = 0;
        }
    }

    public override string ToString()
    {
        lock (_gate)
            return string.Create(CultureInfo.InvariantCulture,
                $"{_last:0.00} ms (avg {(_count == 0 ? 0 : _total / _count):0.00}, max {_max:0.00})")
                + (_previousMax is { } previous ? string.Create(CultureInfo.InvariantCulture, $"  previous max {previous:0.00}") : "");
    }

    /// <summary>Hours, minutes and seconds; the hours keep counting past a day.</summary>
    public static string Elapsed(TimeSpan time) =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}");
}
