using System.Text.Json;
using System.Text.RegularExpressions;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Game;

namespace BuffList;

/// <summary>Everything that is a simple switch or number: edited in the overlay menu (Insert), saved to data\settings\Buff list.json.</summary>
public sealed class BuffListSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(true);
    [Menu("Show flasks")] public ToggleNode ShowFlasks { get; set; } = new(true);
    [Menu("Show timers", "Seconds left next to each effect")] public ToggleNode ShowTimers { get; set; } = new(true);
    [Menu("Show timer bars", "A thin bar under each timed effect")] public ToggleNode ShowTimerBars { get; set; } = new(true);
    [Menu("Use RePoE names", "Use human-readable names from RePoE buffs.json when no friendlyName override is set")] public ToggleNode UseRePoENames { get; set; } = new(true);
    [Menu("Color debuffs", "Tint debuffs, ailments, hexes and marks")] public ToggleNode ColorDebuffs { get; set; } = new(true);
    [Menu("Hide internal effects", "Hide effects the game data marks invisible. Flask effects stay (see Show flasks)")] public ToggleNode HideInternal { get; set; } = new(false);
    [Menu("Max lines")] public RangeNode<int> MaxLines { get; set; } = new(15, 1, 50);
    [Menu("Buff list X")] public RangeNode<int> X { get; set; } = new(260, 0, 3840);
    [Menu("Buff list Y")] public RangeNode<int> Y { get; set; } = new(20, 0, 2160);
    [Menu("Enable alerts", "Notify via log/beep when matching buffs or flasks are about to expire")]
    public ToggleNode EnableAlerts { get; set; } = new(false);
    [Menu("Alert on low flasks", "Trigger an alert when an active flask falls below the threshold")]
    public ToggleNode AlertOnFlaskLow { get; set; } = new(true);
    [Menu("Low-time threshold (s)", "Seconds remaining before a buff/flask triggers an alert")]
    public RangeNode<float> AlertLowTimeSeconds { get; set; } = new(2.0f, 0.5f, 10.0f);
    [Menu("Alert sound", "Play a short beep via PluginNotifier when an alert fires")]
    public ToggleNode AlertSound { get; set; } = new(true);
    [Menu("Alert cooldown (ms)", "Minimum delay between alert sounds")]
    public RangeNode<int> AlertCooldownMs { get; set; } = new(1500, 250, 10000);
}

/// <summary>
/// The two free-form lists, edited by hand in data\BuffList.json (created with defaults on first run, reloaded
/// within a couple of seconds of saving). They stay in a file because the menu has no list editor yet.
/// </summary>
public sealed class BuffListFile
{
    public string Help { get; set; } =
        "Names are the game's internal effect ids. 'hide' takes exact names or * wildcards (case-insensitive), " +
        "for example \"*sprint*\". 'friendlyNames' maps an internal name to the text to show instead. " +
        "Flasks, timers, timer bars, line count and position are set in the overlay menu (Insert). " +
        "Every name the game has shown you is listed in BuffList.seen.txt. Changes apply within a couple of seconds.";

    public List<string> Hide { get; set; } = new()
    {
        "minimum_sprint_period",
        "post_dodge_roll_sprint",
        "sprint_heavy_stunnable",
    };

    public Dictionary<string, string> FriendlyNames { get; set; } = new();

    /// <summary>Optional effect names or * wildcards that trigger a low-time alert when Enable Alerts is on.</summary>
    public List<string> Alerts { get; set; } = new();
}

/// <summary>
/// Read-only overlay plugin: lists the local player's active buffs and debuffs with a live countdown.
/// Switches and numbers live in the overlay menu; noisy internal effects are hidden and renamed through
/// data\BuffList.json.
/// </summary>
public sealed class BuffListPlugin : BaseSettingsPlugin<BuffListSettings>
{
    // HiddenByName caches the hide-pattern result per effect name. It is only touched from Tick(), never from Render().
    private sealed record Config(
        BuffListFile Values,
        IReadOnlyList<Regex> HidePatterns,
        IReadOnlyList<Regex> AlertPatterns,
        IReadOnlyDictionary<string, string> Names)
    {
        public Dictionary<string, bool> HiddenByName { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, bool> AlertByName { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed record Snapshot(IReadOnlyList<BuffInfo> Visible, int Hidden, long TakenAt);

    // ---- tuning constants -----------------------------------------------------------------------------------

    private const int ReloadCheckIntervalMs = 2000;  // how often the lists file timestamp is checked

    private const float TitleHeight = 22f;
    private const float RowHeight = 20f;             // line spacing without timer bars
    private const float RowHeightWithBar = 22f;      // line spacing with timer bars
    private const float BarOffsetY = 17f;            // bar top, relative to the line's text
    private const float BarHeight = 3f;
    private const float BarWidth = 160f;             // fixed width for the timer bars

    private const float PermanentThresholdSeconds = 100000f; // anything longer is shown without a timer

    // TEMPORARY: effect type logging. Writes each distinct "name<TAB>type" pair to data\BuffList.types.txt (the simple
    // name -> type map) and a richer line per distinct combination of name, type, duration kind, source, flask slot,
    // stack kind and entry kind to data\BuffList.details.txt, so the buff type byte can be mapped from normal play.
    // To remove it: delete this constant, the fields marked TEMPORARY, the section "TEMPORARY: effect type logging",
    // and the two lines marked TEMPORARY.
    private static readonly bool LogEffectTypes = true; // static readonly (not const) so flipping it gives no unreachable-code warning

    // All colors must be fully opaque (alpha FF).
    private const uint ColorTitle = 0xFFFFFFFF;
    private const uint ColorBuff = 0xFFE0E0E0;
    private const uint ColorDebuff = 0xFFFF8080;
    private const uint ColorFlask = 0xFF80FF80;
    private const uint ColorMore = 0xFF909090;
    private const uint ColorBarBack = 0xFF303030;
    private const uint ColorBarBuff = 0xFFA0A0A0;
    private const uint ColorBarDebuff = 0xFFD05050;
    private const uint ColorBarFlask = 0xFF50C050;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private string _listsPath = "";
    private string _seenPath = "";
    private string _typesPath = "";                                         // TEMPORARY: effect type logging
    private string _detailsPath = "";                                       // TEMPORARY: effect type logging
    private readonly HashSet<string> _seenTypes = new(StringComparer.Ordinal); // TEMPORARY: effect type logging
    private readonly HashSet<string> _seenDetails = new(StringComparer.Ordinal); // TEMPORARY: effect type logging
    private readonly HashSet<byte> _announcedTypes = new();
    private DateTime _lastWrite = DateTime.MinValue;
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _alerted = new(StringComparer.OrdinalIgnoreCase);

    private volatile Config _config = BuildConfig(new BuffListFile());
    private volatile Snapshot? _snapshot;
    private IReadOnlyList<BuffInfo>? _lastBuffs;
    private long _nextReloadCheck;
    private bool _ioErrorLogged; // log a locked/unreadable lists file once, then retry quietly

    public override string PluginName => "Buff list";

    public override bool Initialise()
    {
        var dir = GameController.DataDirectory;
        _listsPath = Path.Combine(dir, "BuffList.json");
        _seenPath = Path.Combine(dir, "BuffList.seen.txt");
        _typesPath = Path.Combine(dir, "BuffList.types.txt");     // TEMPORARY: effect type logging
        _detailsPath = Path.Combine(dir, "BuffList.details.txt"); // TEMPORARY: effect type logging

        MigrateOldSettings();

        try
        {
            if (File.Exists(_seenPath))
                foreach (var line in File.ReadLines(_seenPath))
                    if (line.Trim().Length > 0) _seen.Add(line.Trim());
        }
        catch { /* the seen list is only a convenience */ }

        LoadSeenTypes(); // TEMPORARY: effect type logging
        LoadLists();
        return true;
    }

    // ---- settings -------------------------------------------------------------------------------------------

    /// <summary>
    /// First run after the port: BuffList.json used to hold the switches and numbers too (showFlasks, showTimers,
    /// showTimerBars, maxLines, x, y). Copy them into the new menu settings once, and leave the file alone;
    /// the keys that are now menu settings are simply ignored from then on.
    /// </summary>
    private void MigrateOldSettings()
    {
        if (File.Exists(SettingsPath) || !File.Exists(_listsPath)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(_listsPath),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                var v = p.Value;
                switch (p.Name.ToLowerInvariant())
                {
                    case "showflasks" when v.ValueKind is JsonValueKind.True or JsonValueKind.False: Settings.ShowFlasks.Value = v.GetBoolean(); break;
                    case "showtimers" when v.ValueKind is JsonValueKind.True or JsonValueKind.False: Settings.ShowTimers.Value = v.GetBoolean(); break;
                    case "showtimerbars" when v.ValueKind is JsonValueKind.True or JsonValueKind.False: Settings.ShowTimerBars.Value = v.GetBoolean(); break;
                    case "maxlines" when v.ValueKind == JsonValueKind.Number: Settings.MaxLines.Value = (int)v.GetDouble(); break;
                    case "x" when v.ValueKind == JsonValueKind.Number: Settings.X.Value = (int)v.GetDouble(); break;
                    case "y" when v.ValueKind == JsonValueKind.Number: Settings.Y.Value = (int)v.GetDouble(); break;
                }
            }
            SaveSettings();
            GameController.Log("[buffs] copied the old switches and position from BuffList.json into the menu settings");
        }
        catch (Exception ex)
        {
            GameController.Log($"[buffs] could not migrate the old BuffList.json settings ({ex.Message}); using defaults.");
        }
    }

    private void LoadLists()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_listsPath)!);
            if (!File.Exists(_listsPath))
                File.WriteAllText(_listsPath, JsonSerializer.Serialize(new BuffListFile(), JsonOptions));

            // Remember the timestamp first so a half-edited (invalid) file is only reported once per save.
            _lastWrite = File.GetLastWriteTimeUtc(_listsPath);
            var loaded = JsonSerializer.Deserialize<BuffListFile>(File.ReadAllText(_listsPath), JsonOptions)
                         ?? new BuffListFile();
            _config = BuildConfig(loaded);
            _ioErrorLogged = false;
            GameController.Log($"[buffs] lists loaded from {_listsPath}");
        }
        catch (IOException ex)
        {
            // The file was probably still locked by the editor that is saving it. Forget the timestamp so the
            // next check tries again instead of waiting for another save.
            _lastWrite = DateTime.MinValue;
            if (!_ioErrorLogged)
            {
                _ioErrorLogged = true;
                GameController.Log($"[buffs] could not read {_listsPath} ({ex.Message}); will retry, keeping the previous lists.");
            }
        }
        catch (Exception ex)
        {
            GameController.Log($"[buffs] could not read {_listsPath} ({ex.Message}); keeping the previous lists.");
        }
    }

    private void ReloadIfChanged()
    {
        try
        {
            if (File.GetLastWriteTimeUtc(_listsPath) != _lastWrite) LoadLists();
        }
        catch { /* try again next time */ }
    }

    private static Config BuildConfig(BuffListFile file)
    {
        static List<Regex> CompilePatterns(IEnumerable<string>? items)
        {
            var patterns = new List<Regex>();
            foreach (var pattern in items ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(pattern)) continue;
                try
                {
                    var regex = "^" + Regex.Escape(pattern.Trim()).Replace("\\*", ".*") + "$";
                    patterns.Add(new Regex(regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
                }
                catch (ArgumentException) { /* skip a pattern that cannot be used */ }
            }
            return patterns;
        }

        var hidePatterns = CompilePatterns(file.Hide);
        var alertPatterns = CompilePatterns(file.Alerts);

        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (file.FriendlyNames is not null)
            foreach (var (key, value) in file.FriendlyNames)
                if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value)) names[key.Trim()] = value;

        return new Config(file, hidePatterns, alertPatterns, names);
    }

    private void CheckAlerts(Config config, IReadOnlyList<BuffInfo> buffs)
    {
        if (!Settings.EnableAlerts.Value)
        {
            _alerted.Clear();
            return;
        }

        var threshold = Settings.AlertLowTimeSeconds.Value;
        var activeLow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var buff in buffs)
        {
            if (IsPermanent(buff.TimeLeft) || buff.TotalTime <= 0f) continue;

            var matches = Settings.AlertOnFlaskLow.Value && buff.IsFlask;
            if (!matches && config.AlertPatterns.Count > 0)
            {
                if (!config.AlertByName.TryGetValue(buff.Name, out matches))
                {
                    matches = config.AlertPatterns.Any(r => r.IsMatch(buff.Name));
                    config.AlertByName[buff.Name] = matches;
                }
            }
            if (!matches) continue;

            if (buff.TimeLeft <= threshold)
            {
                activeLow.Add(buff.Name);
                if (_alerted.Add(buff.Name))
                {
                    var label = config.Names.TryGetValue(buff.Name, out var friendly) ? friendly : buff.Name;
                    Notifier?.Log(PluginName, $"{label} low ({buff.TimeLeft:0.0}s left)");
                    if (Settings.AlertSound.Value)
                        Notifier?.TryBeep(880, 100, Settings.AlertCooldownMs.Value);
                }
            }
        }

        _alerted.IntersectWith(activeLow);
    }

    /// <summary>Call from Tick() only: it fills the per-config cache.</summary>
    private bool IsHidden(Config config, BuffInfo buff)
    {
        if (!Settings.ShowFlasks.Value && buff.IsFlask) return true;
        // By the Invisible flag, not type 18: that type only means "no category" and includes visible skill buffs.
        // Flask effects are flagged invisible too, so they are left to the Show flasks setting.
        if (Settings.HideInternal.Value && !buff.IsFlask
            && RePoEData.TryGetBuff(buff.Name, out var data) && data.Invisible) return true;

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

    /// <summary>Says once per session when an effect has a type number that <see cref="BuffKind"/> does not list.</summary>
    private void AnnounceNewTypes(IEnumerable<BuffInfo> buffs)
    {
        foreach (var buff in buffs)
        {
            // Type 0 is skipped: it is what an unreadable definition gives.
            if (buff.BuffType == 0 || buff.Kind != BuffKind.Unknown || !_announcedTypes.Add(buff.BuffType)) continue;

            var category = RePoEData.TryGetBuff(buff.Name, out var data) && data.Category is { Length: > 0 } c
                ? c
                : "none in RePoE";
            Notifier?.Log(PluginName, $"new effect type {buff.BuffType}: {buff.Name} (category: {category})");
            if (Settings.AlertSound.Value)
                Notifier?.TryBeep(880, 100, Settings.AlertCooldownMs.Value);
        }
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

    // ---- tick (reads the controller's snapshot) --------------------------------------------------------------

    public override void Tick()
    {
        var now = Environment.TickCount64;
        if (now >= _nextReloadCheck)
        {
            _nextReloadCheck = now + ReloadCheckIntervalMs;
            ReloadIfChanged();
        }

        if (!GameController.IsInGame) { _snapshot = null; _lastBuffs = null; return; }

        // The controller re-reads the buffs a few times a second and hands out a new list each time; only
        // process a list once. ReadPlayerBuffs already merges same-named effects and returns them in a stable order.
        var buffs = GameController.Buffs;
        if (ReferenceEquals(buffs, _lastBuffs)) return;
        _lastBuffs = buffs;

        try
        {
            RecordNewNames(buffs);
            RecordTypes(buffs); // TEMPORARY: effect type logging
            AnnounceNewTypes(buffs);
            var config = _config;
            var visible = buffs.Where(b => !IsHidden(config, b)).ToList();
            CheckAlerts(config, buffs);
            _snapshot = new Snapshot(visible, buffs.Count - visible.Count, GameController.BuffsReadAt);
        }
        catch
        {
            // Keep the previous snapshot if processing one list fails.
        }
    }

    // ---- render (draws cached data only) -------------------------------------------------------------------

    public override void Render()
    {
        var snap = _snapshot;
        if (snap is null) return;

        var config = _config;
        float x = Settings.X.Value;
        float y = Settings.Y.Value;
        using var hud = Graphics.Hud(new(Settings.X.Value, Settings.Y.Value));

        var title = snap.Hidden > 0
            ? $"Buffs ({snap.Visible.Count} shown, {snap.Hidden} hidden)"
            : $"Buffs ({snap.Visible.Count})";
        Graphics.DrawText(title, x, y, ColorTitle);
        y += TitleHeight;

        // The game value is read a few times a second; count down smoothly in between.
        var elapsed = (Environment.TickCount64 - snap.TakenAt) / 1000f;
        var maxLines = Settings.MaxLines.Value;
        var showBars = Settings.ShowTimerBars.Value;
        var rowHeight = showBars ? RowHeightWithBar : RowHeight;

        foreach (var buff in snap.Visible.Take(maxLines))
        {
            var isDebuff = Settings.ColorDebuffs.Value && !buff.IsFlask &&
                           (buff.IsDebuff ||
                            (RePoEData.TryGetBuff(buff.Name, out var repoeBuff) &&
                             (repoeBuff.Category.Equals("Debuff", StringComparison.OrdinalIgnoreCase) ||
                              repoeBuff.Category.Equals("Hex", StringComparison.OrdinalIgnoreCase) ||
                              repoeBuff.Category.Equals("Mark", StringComparison.OrdinalIgnoreCase))));
            var textColor = buff.IsFlask ? ColorFlask : isDebuff ? ColorDebuff : ColorBuff;
            var barColor = buff.IsFlask ? ColorBarFlask : isDebuff ? ColorBarDebuff : ColorBarBuff;

            Graphics.DrawText(Describe(config, buff, elapsed), x, y, textColor);

            if (showBars && TryGetBarFraction(buff, elapsed, out var fraction))
                DrawBar(x, y + BarOffsetY, fraction, barColor);

            y += rowHeight;
        }

        if (snap.Visible.Count > maxLines)
            Graphics.DrawText($"... and {snap.Visible.Count - maxLines} more", x, y, ColorMore);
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

    private void DrawBar(float x, float y, float fraction, uint color)
    {
        Graphics.DrawBox(x, y, BarWidth, BarHeight, ColorBarBack);
        if (fraction > 0f)
            Graphics.DrawBox(x, y, BarWidth * fraction, BarHeight, color);
    }

    private string Describe(Config config, BuffInfo buff, float elapsed)
    {
        var label = config.Names.TryGetValue(buff.Name, out var friendly)
            ? friendly
            : Settings.UseRePoENames.Value && RePoEData.TryGetBuff(buff.Name, out var repoeBuff) && repoeBuff.Name.Length > 0
                ? repoeBuff.Name
                : buff.Name;

        var time = IsPermanent(buff.TimeLeft) || !Settings.ShowTimers.Value
            ? ""
            : $"  {Math.Max(0f, buff.TimeLeft - elapsed):0.0}s";
        var stacks = buff.Stacks > 1 ? $"  x{buff.Stacks}" : "";
        return $"{label}{time}{stacks}";
    }
}
