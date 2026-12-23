using System.Diagnostics;
using System.Globalization;

namespace Poe2Overlay.Core.Diagnostics;

/// <summary>
/// Remembers how the program and the game ended, so the next start can say so. Only what is known is recorded: an
/// unhandled exception, or an exit code from the game that means a crash. A marker file shows that the program ended
/// without closing, when nothing could record why. Files are kept in the data folder.
/// </summary>
public sealed class CrashLog
{
    private readonly string _marker, _pending, _history;
    private readonly object _gate = new();
    private bool _ownsMarker;

    public CrashLog(string dataDirectory)
    {
        _marker = Path.Combine(dataDirectory, "running.txt");
        _pending = Path.Combine(dataDirectory, "crash-pending.txt");
        _history = Path.Combine(dataDirectory, "crash.log");
    }

    /// <summary>Reports what was recorded since the last start, then marks this run as started.</summary>
    public void Start(Action<string> log)
    {
        lock (_gate)
        {
            try
            {
                var otherRunning = IsOtherInstanceRunning();
                if (File.Exists(_pending))
                {
                    foreach (var line in File.ReadAllLines(_pending)) log($"[crash] earlier: {line}");
                    log($"[crash] details are in {_history}");
                    File.Delete(_pending);
                }
                else if (File.Exists(_marker) && !otherRunning)
                {
                    log("[crash] the last run ended without closing normally; the cause was not recorded.");
                }

                if (otherRunning) return; // the marker belongs to the other instance
                Directory.CreateDirectory(Path.GetDirectoryName(_marker)!);
                File.WriteAllText(_marker, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
                _ownsMarker = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"[crash] could not use the crash log ({ex.Message}).");
            }
        }
    }

    /// <summary>Records a crash for the next start. <paramref name="detail"/> only goes to crash.log.</summary>
    public void Record(string summary, string? detail = null)
    {
        lock (_gate)
        {
            try
            {
                var line = string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {summary}");
                Directory.CreateDirectory(Path.GetDirectoryName(_pending)!);
                File.AppendAllText(_pending, line + Environment.NewLine);
                File.AppendAllText(_history, line + Environment.NewLine + (detail is null ? "" : detail + Environment.NewLine));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* nothing more can be done */ }
        }
    }

    public void CleanExit()
    {
        lock (_gate)
        {
            if (!_ownsMarker) return;
            try { File.Delete(_marker); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* reported next start */ }
        }
    }

    private bool IsOtherInstanceRunning()
    {
        if (!File.Exists(_marker)) return false;
        if (!int.TryParse(File.ReadAllText(_marker), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            || id == Environment.ProcessId) return false;
        try
        {
            using var other = Process.GetProcessById(id);
            using var current = Process.GetCurrentProcess();
            return other.ProcessName == current.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return false; }
    }

    /// <summary>
    /// What a process exit code says about a crash, or null when it does not show one. Windows reports unhandled
    /// errors as codes from 0xC0000000 up; other codes can come from a normal exit or from being ended by hand.
    /// </summary>
    public static string? DescribeCrashCode(uint code)
    {
        const uint ClosedByCtrlC = 0xC000013A;
        if (code < 0xC0000000 || code == ClosedByCtrlC) return null;
        var name = code switch
        {
            0xC0000005 => "access violation",
            0xC0000017 => "out of memory",
            0xC000001D => "illegal instruction",
            0xC0000094 => "division by zero",
            0xC00000FD => "stack overflow",
            0xC0000374 => "heap corruption",
            0xC0000409 => "fail-fast / stack buffer overrun",
            0xE06D7363 => "unhandled C++ exception",
            _ => "unrecognised error",
        };
        return $"{name} (0x{code:X8})";
    }
}
