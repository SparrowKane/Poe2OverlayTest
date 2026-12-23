using System.Globalization;

namespace Poe2Overlay.Core.Diagnostics;

/// <summary>
/// Temporary: records slow work done by the program or a plugin, with its likely cause, in a text file.
/// Only time spent running our own code is measured, so server lag is not recorded.
/// To remove the feature, set LogSpikes to false in the Host's Program.cs.
/// </summary>
public sealed class SpikeLog
{
    public const double TickLimitMs = 50;  // one tick interval
    public const double DrawLimitMs = 16;  // about one frame at 60 FPS
    private const long RepeatMs = 10_000;  // at most one line per source in this time
    private const long RecentMs = 5_000;
    private const long MaxBytes = 1_000_000;

    private readonly string _path;
    private readonly object _lock = new();
    private readonly Dictionary<string, (long At, int Skipped, double Worst)> _sources = new();
    private long _areaChangedAt = long.MinValue / 2, _pluginsLoadedAt = long.MinValue / 2;

    public SpikeLog(string path) => _path = path;

    public void NoteAreaChange() => Volatile.Write(ref _areaChangedAt, Environment.TickCount64);
    public void NotePluginsLoaded() => Volatile.Write(ref _pluginsLoadedAt, Environment.TickCount64);

    /// <param name="usualCause">What this source spends its time on, used when nothing more specific applies.</param>
    /// <param name="gcMs">Time the process was paused for garbage collection during the measurement.</param>
    public void Report(string source, double ms, double limitMs, double gcMs, string usualCause)
    {
        if (ms < limitMs) return;
        var now = Environment.TickCount64;
        lock (_lock)
        {
            var seen = _sources.TryGetValue(source, out var last);
            if (seen && now - last.At < RepeatMs)
            {
                _sources[source] = (last.At, last.Skipped + 1, Math.Max(last.Worst, ms));
                return;
            }
            _sources[source] = (now, 0, 0);

            var cause = gcMs >= ms / 2 ? "garbage collection pause"
                : now - Volatile.Read(ref _areaChangedAt) < RecentMs ? $"first work after an area change ({usualCause})"
                : now - Volatile.Read(ref _pluginsLoadedAt) < RecentMs ? $"first run after plugins loaded ({usualCause})"
                : usualCause;
            var repeats = seen && last.Skipped > 0
                ? string.Create(CultureInfo.InvariantCulture, $"  | {last.Skipped} more since the last line, worst {last.Worst:0} ms")
                : "";
            var line = string.Create(CultureInfo.InvariantCulture,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {source}  {ms:0} ms (limit {limitMs:0}, gc {gcMs:0} ms)  likely: {cause}{repeats}");
            Append(line);
        }
    }

    /// <summary>Appends a line with the time, whatever its duration and without the repeat limit.</summary>
    public void Note(string text)
    {
        lock (_lock)
            Append(string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {text}"));
    }

    private void Append(string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            if (File.Exists(_path) && new FileInfo(_path).Length > MaxBytes) File.Move(_path, _path + ".old", true);
            File.AppendAllText(_path, line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* logging must never stop the program */ }
    }
}
