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
        "'showTimerBars' draws a thin bar under each timed effect. " +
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
    public bool ShowTimerBars { get; set; } = true;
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
    // HiddenByName caches the hide-pattern result per effect name. It is only touched from Tick(), never from Render().
    private sealed record Config(
        BuffListSettings Values,
        IReadOnlyList<Regex> HidePatterns,
        IReadOnlyDictionary<string, string> Names)
    {
        public Dictionary<string, bool> HiddenByName { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed record Snapshot(IReadOnlyList<BuffInfo> Visible, int Hidden, long TakenAt);

    // ---- tuning constants -----------------------------------------------------------------------------------

    private const int ReadIntervalMs = 250;          // how often game data is read
    private const int ReloadCheckIntervalMs = 2000;  // how often the settings file timestamp is checked
    private const int MaxLinesLimit = 50;

    private const float TitleHeight = 22f;
    private const float RowHeight = 20f;             // line spacing without timer bars
    private const float RowHeightWithBar = 22f;      // line spacing with timer bars
    private const float BarOffsetY = 17f;            // bar top, relative to the line's text
    private const float BarHeight = 3f;
    private const float BarWidth = 160f;             // the canvas cannot measure text, so bars have a fixed width

    private const float PermanentThresholdSeconds = 100000f; // anything longer is shown without a timer

    // TEMPORARY: effect type logging. Writes each distinct "name<TAB>type" pair to data\BuffList.types.txt (the simple
    // name -> type map) and a richer line per distinct combination of name, type, duration kind, source, flask slot,
    // stack kind and entry kind to data\BuffList.details.txt, so the buff type byte can be mapped from normal play.
    // To remove it: delete this constant, the fields marked TEMPORARY, the section "TEMPORARY: effect type logging",
    // and the two lines marked TEMPORARY.
    private static readonly bool LogEffectTypes = true; // static readonly (not const) so flipping it gives no unreachable-code warning

    // All colors must be fully opaque (alpha FF): the overlay window uses a transparency key, and translucent
    // colors would blend with it and leave fringes.
    private const uint ColorTitle = 0xFFFFFFFF;
    private const uint ColorBuff = 0xFFE0E0E0;
    private const uint ColorFlask = 0xFF80FF80;
    private const uint ColorMore = 0xFF909090;
    private const uint ColorBarBack = 0xFF303030;
    private const uint ColorBarBuff = 0xFFA0A0A0;
    private const uint ColorBarFlask = 0xFF50C050;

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
    private string _typesPath = "";                                         // TEMPORARY: effect type logging
    private string _detailsPath = "";                                       // TEMPORARY: effect type logging
    private readonly HashSet<string> _seenTypes = new(StringComparer.Ordinal); // TEMPORARY: effect type logging
    private readonly HashSet<string> _seenDetails = new(StringComparer.Ordinal); // TEMPORARY: effect type logging
    private DateTime _lastWrite = DateTime.MinValue;
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);

    private volatile Config _config = BuildConfig(new BuffListSettings());
    private volatile Snapshot? _snapshot;
    private long _nextReadAt;
    private long _nextReloadCheck;
    private bool _ioErrorLogged; // log a locked/unreadable settings file once, then retry quietly

    public string Name => "Buff list";
    public void Shutdown() { }

    public void Initialize(PluginContext context)
    {
        _ctx = context;
        _settingsPath = Path.Combine(context.DataDirectory, "BuffList.json");
        _seenPath = Path.Combine(context.DataDirectory, "BuffList.seen.txt");
        _typesPath = Path.Combine(context.DataDirectory, "BuffList.types.txt"); // TEMPORARY: effect type logging
        _detailsPath = Path.Combine(context.DataDirectory, "BuffList.details.txt"); // TEMPORARY: effect type logging

        try
        {
            if (File.Exists(_seenPath))
                foreach (var line in File.ReadLines(_seenPath))
                    if (line.Trim().Length > 0) _seen.Add(line.Trim());
        }
        catch { /* the seen list is only a convenience */ }

        LoadSeenTypes(); // TEMPORARY: effect type logging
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

            // Remember the timestamp first so a half-edited (invalid) file is only reported once per save.
            _lastWrite = File.GetLastWriteTimeUtc(_settingsPath);
            var loaded = JsonSerializer.Deserialize<BuffListSettings>(File.ReadAllText(_settingsPath), JsonOptions)
                         ?? new BuffListSettings();
            _config = BuildConfig(loaded);
            _ioErrorLogged = false;
            _ctx?.Log($"[buffs] settings loaded from {_settingsPath}");
        }
        catch (IOException ex)
        {
            // The file was probably still locked by the editor that is saving it. Forget the timestamp so the
            // next check tries again instead of waiting for another save.
            _lastWrite = DateTime.MinValue;
            if (!_ioErrorLogged)
            {
                _ioErrorLogged = true;
                _ctx?.Log($"[buffs] could not read {_settingsPath} ({ex.Message}); will retry, keeping the previous settings.");
            }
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
        // Normalise values that would otherwise break drawing.
        settings.MaxLines = Math.Clamp(settings.MaxLines, 1, MaxLinesLimit);
        if (!float.IsFinite(settings.X) || settings.X < 0f) settings.X = 0f;
        if (!float.IsFinite(settings.Y) || settings.Y < 0f) settings.Y = 0f;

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

    /// <summary>Call from Tick() only: it fills the per-config cache.</summary>
    private static bool IsHidden(Config config, BuffInfo buff)
    {
        if (!config.Values.ShowFlasks && buff.IsFlask) return true;

        if (!config.HiddenByName.TryGetValue(buff.Name, out var hidden))
        {
            hidden = config.HidePatterns.Any(r => r.IsMatch(buff.Name));
            config.HiddenByName[buff.Name] = hidden;
        }
        return hidden;
    }

    /// <summary>Appends any effect name not seen before to BuffList.seen.txt (one write per batch).</summary>
    private void RecordNewNames(IEnumerable<BuffInfo> buffs)
    {
        List<string>? fresh = null;
        foreach (var buff in buffs)
            if (_seen.Add(buff.Name)) (fresh ??= new List<string>()).Add(buff.Name);

        if (fresh is null) return;
        try { File.AppendAllLines(_seenPath, fresh); }
        catch { /* ignore: not essential */ }
    }

    // ---- TEMPORARY: effect type logging --------------------------------------------------------------------

    // Columns 0-6 identify a line; the sample columns hold the first values seen for that combination.
    // "entries" is single when one status effect carried the name, multi when several were merged (see BuffInfo.Entries).
    private const string DetailsHeader =
        "# name\ttype\tduration\tsource\tflaskSlot\tstacks\tentries\tsampleTotalSeconds\tsampleStacks\tsampleEntries\tsampleRawStage";
    private const string OldDetailsHeader =
        "# name\ttype\tduration\tsource\tflaskSlot\tstacks\tsampleTotalSeconds\tsampleStacks\tsampleRawStage";

    private void LoadSeenTypes()
    {
        if (!LogEffectTypes) return;
        try
        {
            if (File.Exists(_typesPath))
                foreach (var line in File.ReadLines(_typesPath))
                    if (line.Trim().Length > 0) _seenTypes.Add(line.Trim());

            if (File.Exists(_detailsPath))
            {
                var lines = MigrateDetails(File.ReadAllLines(_detailsPath), out var migrated);
                if (migrated) File.WriteAllLines(_detailsPath, lines);

                foreach (var line in lines)
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    var cols = line.Split('\t');
                    if (cols.Length >= 7) _seenDetails.Add(string.Join('\t', cols.Take(7)));
                }
            }
        }
        catch { /* only a convenience */ }
    }

    /// <summary>
    /// Brings a details file written before the entries columns existed up to the current layout. A line whose
    /// stack kind was single must have come from exactly one entry (its charge count was 1), so it becomes
    /// entries = single. A multi line could have been one entry or several, so it is marked unknown, which makes the
    /// effect log again the next time it is seen.
    /// </summary>
    private static string[] MigrateDetails(string[] lines, out bool migrated)
    {
        migrated = false;
        var result = new string[lines.Length];
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line == OldDetailsHeader) { result[i] = DetailsHeader; migrated = true; continue; }

            var cols = line.Split('\t');
            if (line.Length > 0 && line[0] != '#' && cols.Length == 9)
            {
                var single = cols[5] == "single";
                var list = cols.ToList();
                list.Insert(6, single ? "single" : "unknown");  // entries
                list.Insert(9, single ? "1" : "?");              // sampleEntries
                line = string.Join('\t', list);
                migrated = true;
            }
            result[i] = line;
        }
        return result;
    }

    /// <summary>
    /// Appends every effect name/type pair not seen before to BuffList.types.txt, and every new combination of
    /// name, type, duration kind, source, flask slot, stack kind and entry kind to BuffList.details.txt. Includes effects
    /// hidden in the overlay.
    /// </summary>
    private void RecordTypes(IEnumerable<BuffInfo> buffs)
    {
        if (!LogEffectTypes) return;

        List<string>? freshTypes = null;
        List<string>? freshDetails = null;
        foreach (var buff in buffs)
        {
            var typeLine = $"{buff.Name}\t{buff.BuffType}";
            if (_seenTypes.Add(typeLine)) (freshTypes ??= new List<string>()).Add(typeLine);

            var duration = IsPermanent(buff.TotalTime) || buff.TotalTime <= 0f ? "permanent" : "timed";
            var stacks = buff.Stacks > 1 ? "multi" : "single";
            var entries = buff.Entries > 1 ? "multi" : "single";
            var key = string.Join('\t', buff.Name, buff.BuffType, duration, buff.Source, buff.FlaskSlot, stacks, entries);
            if (!_seenDetails.Add(key)) continue;

            var total = duration == "timed" ? buff.TotalTime.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "-";
            (freshDetails ??= new List<string>()).Add($"{key}\t{total}\t{buff.Stacks}\t{buff.Entries}\t{buff.RawStage}");
        }

        try
        {
            if (freshTypes is not null) File.AppendAllLines(_typesPath, freshTypes);
            if (freshDetails is not null)
            {
                if (!File.Exists(_detailsPath)) File.AppendAllLines(_detailsPath, new[] { DetailsHeader });
                File.AppendAllLines(_detailsPath, freshDetails);
            }
        }
        catch { /* ignore: not essential */ }
    }

    // ---- tick (reads game data) ----------------------------------------------------------------------------

    public void Tick()
    {
        if (_ctx is null) return;
        var now = Environment.TickCount64;
        if (now < _nextReadAt) return;
        _nextReadAt = now + ReadIntervalMs;

        if (now >= _nextReloadCheck)
        {
            _nextReloadCheck = now + ReloadCheckIntervalMs;
            ReloadIfChanged();
        }

        try
        {
            // ReadPlayerBuffs already merges same-named effects and returns them in a stable order.
            var buffs = _ctx.Game.ReadPlayerBuffs();
            if (buffs is null) { _snapshot = null; return; }

            RecordNewNames(buffs);
            RecordTypes(buffs); // TEMPORARY: effect type logging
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
        canvas.Text(x, y, title, ColorTitle);
        y += TitleHeight;

        // The game value is read a few times a second; count down smoothly in between.
        var elapsed = (Environment.TickCount64 - snap.TakenAt) / 1000f;
        var maxLines = settings.MaxLines; // already clamped in BuildConfig
        var rowHeight = settings.ShowTimerBars ? RowHeightWithBar : RowHeight;

        foreach (var buff in snap.Visible.Take(maxLines))
        {
            canvas.Text(x, y, Describe(config, buff, elapsed), buff.IsFlask ? ColorFlask : ColorBuff);

            if (settings.ShowTimerBars && TryGetBarFraction(buff, elapsed, out var fraction))
                DrawBar(canvas, x, y + BarOffsetY, fraction, buff.IsFlask ? ColorBarFlask : ColorBarBuff);

            y += rowHeight;
        }

        if (snap.Visible.Count > maxLines)
            canvas.Text(x, y, $"... and {snap.Visible.Count - maxLines} more", ColorMore);
    }

    private static bool IsPermanent(float seconds) =>
        float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds > PermanentThresholdSeconds;

    /// <summary>Fraction of the effect's duration that is left, or false when there is no meaningful duration.</summary>
    private static bool TryGetBarFraction(BuffInfo buff, float elapsed, out float fraction)
    {
        fraction = 0f;
        if (IsPermanent(buff.TimeLeft) || IsPermanent(buff.TotalTime) || buff.TotalTime <= 0f) return false;
        fraction = Math.Clamp((buff.TimeLeft - elapsed) / buff.TotalTime, 0f, 1f);
        return true;
    }

    private static void DrawBar(IOverlayCanvas canvas, float x, float y, float fraction, uint color)
    {
        canvas.Rect(x, y, BarWidth, BarHeight, ColorBarBack, filled: true);
        if (fraction > 0f)
            canvas.Rect(x, y, BarWidth * fraction, BarHeight, color, filled: true);
    }

    private static string Describe(Config config, BuffInfo buff, float elapsed)
    {
        var label = config.Names.TryGetValue(buff.Name, out var friendly) ? friendly : buff.Name;

        var time = IsPermanent(buff.TimeLeft) || !config.Values.ShowTimers
            ? ""
            : $"  {Math.Max(0f, buff.TimeLeft - elapsed):0.0}s";
        var stacks = buff.Stacks > 1 ? $"  x{buff.Stacks}" : "";
        return $"{label}{time}{stacks}";
    }
}
