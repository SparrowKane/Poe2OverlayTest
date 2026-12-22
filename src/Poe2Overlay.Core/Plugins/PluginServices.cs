using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Poe2Overlay.Core.Plugins;

/// <summary>
/// Scoped local file storage for a single plugin under <c>data/plugin-storage/&lt;plugin&gt;/</c>.
/// Supports state persistence, session logs, and exports while preventing path traversal outside the plugin folder.
/// </summary>
public sealed class PluginStorage
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _root;
    private readonly object _gate = new();

    public PluginStorage(string dataDirectory, string pluginName)
    {
        var safeName = SanitizeSegment(pluginName);
        _root = Path.GetFullPath(Path.Combine(dataDirectory, "plugin-storage", safeName));
    }

    public string RootDirectory => _root;

    public bool Exists(string relativePath) => File.Exists(ResolvePath(relativePath));

    public string? ReadText(string relativePath)
    {
        var path = ResolvePath(relativePath);
        return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
    }

    public void WriteText(string relativePath, string content)
    {
        var path = ResolvePath(relativePath);
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, content, Encoding.UTF8);
            File.Move(temp, path, overwrite: true);
        }
    }

    public void AppendLine(string relativePath, string line)
    {
        var path = ResolvePath(relativePath);
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
        }
    }

    public T? ReadJson<T>(string relativePath)
    {
        var text = ReadText(relativePath);
        return text is null ? default : JsonSerializer.Deserialize<T>(text, JsonOptions);
    }

    public void WriteJson<T>(string relativePath, T value) =>
        WriteText(relativePath, JsonSerializer.Serialize(value, JsonOptions));

    public bool Delete(string relativePath)
    {
        var path = ResolvePath(relativePath);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    public IReadOnlyList<string> ListFiles(string searchPattern = "*")
    {
        if (!Directory.Exists(_root)) return Array.Empty<string>();
        return Directory.EnumerateFiles(_root, searchPattern, SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(_root, p))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Resolves a relative path inside <see cref="RootDirectory"/>, throwing if it escapes the sandbox folder.</summary>
    public string ResolvePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new ArgumentException("Relative path cannot be empty.", nameof(relativePath));
        if (Path.IsPathRooted(relativePath))
            throw new UnauthorizedAccessException("Absolute paths are not allowed in PluginStorage.");

        var full = Path.GetFullPath(Path.Combine(_root, relativePath));
        var rootWithSep = _root.EndsWith(Path.DirectorySeparatorChar) ? _root : _root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase) &&
            !full.Equals(_root, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException($"Path '{relativePath}' escapes plugin storage directory.");
        }
        return full;
    }

    private static string SanitizeSegment(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "default";
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name.Trim())
            sb.Append(invalid.Contains(ch) ? '_' : ch);
        var result = sb.ToString().Trim('.', ' ');
        return result.Length == 0 ? "default" : result;
    }
}

/// <summary>
/// Lightweight notification service for plugins (rate-limited audio alerts and prefixed log messages).
/// </summary>
public sealed class PluginNotifier
{
    private readonly Action<string> _log;
    private long _lastAlertAt;

    public PluginNotifier(Action<string> log) => _log = log;

    /// <summary>Logs a notification message with a <c>[alert]</c> prefix.</summary>
    public void Log(string pluginName, string message) => _log($"[alert:{pluginName}] {message}");

    /// <summary>Plays a short console beep asynchronously if at least <paramref name="cooldownMs"/> has passed since the last alert.</summary>
    public bool TryBeep(int frequencyHz = 880, int durationMs = 120, int cooldownMs = 500)
    {
        if (!CanAlert(cooldownMs)) return false;
        if (!OperatingSystem.IsWindows()) return true;

        var freq = Math.Clamp(frequencyHz, 37, 32767);
        var dur = Math.Clamp(durationMs, 10, 2000);
        _ = Task.Run(() =>
        {
            try { Console.Beep(freq, dur); }
            catch { /* audio device unavailable or redirected */ }
        });
        return true;
    }

    [DllImport("user32.dll")]
    private static extern bool MessageBeep(uint uType);

    /// <summary>Plays a standard Windows system exclamation sound if off cooldown.</summary>
    public bool TrySystemAlert(int cooldownMs = 500)
    {
        if (!CanAlert(cooldownMs)) return false;
        try
        {
            if (OperatingSystem.IsWindows())
                return MessageBeep(0x40); // MB_ICONASTERISK
            return false;
        }
        catch
        {
            return false;
        }
    }

    private bool CanAlert(int cooldownMs)
    {
        var now = Environment.TickCount64;
        var prev = Interlocked.Read(ref _lastAlertAt);
        if (now - prev < cooldownMs) return false;
        return Interlocked.CompareExchange(ref _lastAlertAt, now, prev) == prev;
    }
}

/// <summary>
/// Shared outbound HTTP helper for plugins that declare <see cref="PluginCapabilities.Network"/>
/// (e.g., webhooks, price-check APIs, or external dashboards).
/// </summary>
public sealed class PluginHttpClient
{
    private static readonly HttpClient Shared = new()
    {
        Timeout = TimeSpan.FromSeconds(10),
    };

    public Task<string> GetStringAsync(string url, CancellationToken ct = default)
    {
        ValidateHttpUrl(url);
        return Shared.GetStringAsync(url, ct);
    }

    public async Task<HttpResponseMessage> PostJsonAsync(string url, string jsonBody, CancellationToken ct = default)
    {
        ValidateHttpUrl(url);
        using var content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        return await Shared.PostAsync(url, content, ct).ConfigureAwait(false);
    }

    private static void ValidateHttpUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException($"Only absolute http/https URLs are permitted: '{url}'", nameof(url));
        }
    }
}
