using System.Text.Json;
using System.Text.RegularExpressions;
using Poe2Overlay.Core.Game;
using Poe2Overlay.Core.Plugins;

namespace BuffList;

/// <summary>Settings file: data\BuffList.json (created with defaults on first run, reloaded when you save it).</summary>
public sealed class BuffListSettings
{
    public string Help { get; set; } =
        "Names are the game's internal effect ids. 'hide' takes exact names or * wildcards (case-insensitive), " +
        "for example \"*sprint*\". 'friendlyNames' maps an internal name to the text to show instead. " +
        "Every name the game has shown you is listed in BuffList.seen.txt. Changes apply within a couple of seconds.";

    public List<string> Hide { get; set; } = new()
    {
        "minimum_sprint_period",
        "post_dodge_roll_sprint",
        "sprint_heavy_stunnable",
    };

    public Dictionary<string, string> FriendlyNames { get; set; } = new();
    public bool ShowFlasks { get; set; } = true;
    public bool ShowTimers { get; set; } = true;
    public int MaxLines { get; set; } = 15;
    public float X { get; set; } = 260f;
    public float Y { get; set; } = 20f;
}

/// <summary>
/// Read-only overlay plugin: lists the local player's active buffs and debuffs with a live countdown.
/// Noisy internal effects can be hidden and renamed through data\BuffList.json.
/// </summary>
public sealed class BuffListPlugin : IPlugin
{
    private sealed record Config(BuffListSettings Values, IReadOnlyList<Regex> HidePatterns, IReadOnlyDictionary<string, string> Names);
    private sealed record Snapshot(IReadOnlyList<BuffInfo> Visible, int Hidden, long TakenAt);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private PluginContext? _ctx;
    private string _settingsPath = "";
    private string _seenPath = "";
    private DateTime _lastWrite = DateTime.MinValue;
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);

    private volatile Config _config = BuildConfig(new BuffListSettings());
    private volatile Snapshot? _snapshot;
    private long _nextReadAt;
    private long _nextReloadCheck;

    public string Name => "Buff list";
    public void Shutdown() { }

    public void Initialize(PluginContext context)
    {
        _ctx = context;
        _settingsPath = Path.Combine(context.DataDirectory, "BuffList.json");
        _seenPath = Path.Combine(context.DataDirectory, "BuffList.seen.txt");

        try
        {
            if (File.Exists(_seenPath))
                foreach (var line in File.ReadLines(_seenPath))
                    if (line.Trim().Length > 0) _seen.Add(line.Trim());
        }
        catch { /* the seen list is only a convenience */ }

        LoadSettings();
    }

    // ---- settings -------------------------------------------------------------------------------------------

    private void LoadSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            if (!File.Exists(_settingsPath))
                File.WriteAllText(_settingsPath, JsonSerializer.Serialize(new BuffListSettings(), JsonOptions));

            // Remember the timestamp first so a half-edited file is only reported once per save.
            _lastWrite = File.GetLastWriteTimeUtc(_settingsPath);
            var loaded = JsonSerializer.Deserialize<BuffListSettings>(File.ReadAllText(_settingsPath), JsonOptions)
                         ?? new BuffListSettings();
            _config = BuildConfig(loaded);
            _ctx?.Log($"[buffs] settings loaded from {_settingsPath}");
        }
        catch (Exception ex)
        {
            _ctx?.Log($"[buffs] could not read {_settingsPath} ({ex.Message}); keeping the previous settings.");
        }
    }

    private void ReloadIfChanged()
    {
        try
        {
            if (File.GetLastWriteTimeUtc(_settingsPath) != _lastWrite) LoadSettings();
        }
        catch { /* try again next time */ }
    }

    private static Config BuildConfig(BuffListSettings settings)
    {
        var patterns = new List<Regex>();
        foreach (var pattern in settings.Hide ?? new List<string>())
        {
            if (string.IsNullOrWhiteSpace(pattern)) continue;
            try
            {
                var regex = "^" + Regex.Escape(pattern.Trim()).Replace("\\*", ".*") + "$";
                patterns.Add(new Regex(regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
            }
            catch (ArgumentException) { /* skip a pattern that cannot be used */ }
        }

        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (settings.FriendlyNames is not null)
            foreach (var (key, value) in settings.FriendlyNames)
                if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value)) names[key.Trim()] = value;

        return new Config(settings, patterns, names);
    }

    private static bool IsHidden(Config config, BuffInfo buff) =>
        (!config.Values.ShowFlasks && buff.IsFlask) || config.HidePatterns.Any(r => r.IsMatch(buff.Name));

    /// <summary>Appends any effect name not seen before to BuffList.seen.txt so you can copy it into 'hide'.</summary>
    private void RecordNewNames(IEnumerable<BuffInfo> buffs)
    {
        foreach (var buff in buffs)
        {
            if (!_seen.Add(buff.Name)) continue;
            try { File.AppendAllText(_seenPath, buff.Name + Environment.NewLine); }
            catch { /* ignore: not essential */ }
        }
    }

    // ---- tick (reads game data) ----------------------------------------------------------------------------

    public void Tick()
    {
        if (_ctx is null) return;
        var now = Environment.TickCount64;
        if (now < _nextReadAt) return;
        _nextReadAt = now + 250;

        if (now >= _nextReloadCheck)
        {
            _nextReloadCheck = now + 2000;
            ReloadIfChanged();
        }

        try
        {
            var buffs = _ctx.Game.ReadPlayerBuffs();
            if (buffs is null) { _snapshot = null; return; }

            RecordNewNames(buffs);
            var config = _config;
            var visible = buffs.Where(b => !IsHidden(config, b)).ToList();
            _snapshot = new Snapshot(visible, buffs.Count - visible.Count, now);
        }
        catch
        {
            // Keep the previous snapshot if one read fails.
        }
    }

    // ---- render (draws cached data only) -------------------------------------------------------------------

    public void Render(IOverlayCanvas canvas)
    {
        var snap = _snapshot;
        if (snap is null) return;

        var config = _config;
        var settings = config.Values;
        var x = settings.X;
        var y = settings.Y;

        var title = snap.Hidden > 0
            ? $"Buffs ({snap.Visible.Count} shown, {snap.Hidden} hidden)"
            : $"Buffs ({snap.Visible.Count})";
        canvas.Text(x, y, title, 0xFFFFFFFF);
        y += 22;

        // The game value is read a few times a second; count down smoothly in between.
        var elapsed = (Environment.TickCount64 - snap.TakenAt) / 1000f;
        var maxLines = Math.Clamp(settings.MaxLines, 1, 50);

        foreach (var buff in snap.Visible.Take(maxLines))
        {
            var color = buff.IsFlask ? 0xFF80FF80u : 0xFFE0E0E0u;
            canvas.Text(x, y, Describe(config, buff, elapsed), color);
            y += 20;
        }

        if (snap.Visible.Count > maxLines)
            canvas.Text(x, y, $"... and {snap.Visible.Count - maxLines} more", 0xFF909090);
    }

    private static string Describe(Config config, BuffInfo buff, float elapsed)
    {
        var label = config.Names.TryGetValue(buff.Name, out var friendly) ? friendly : buff.Name;

        var permanent = float.IsNaN(buff.TimeLeft) || float.IsInfinity(buff.TimeLeft) || buff.TimeLeft > 100000f;
        var time = permanent || !config.Values.ShowTimers ? "" : $"  {Math.Max(0f, buff.TimeLeft - elapsed):0.0}s";
        var stacks = buff.Stacks > 1 ? $"  x{buff.Stacks}" : "";
        return $"{label}{time}{stacks}";
    }
}
