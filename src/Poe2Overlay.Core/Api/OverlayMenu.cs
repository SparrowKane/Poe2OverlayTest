using System.Drawing;
using System.Numerics;
using System.Reflection;
using ImGuiNET;
using Poe2Overlay.Core.Plugins;

namespace Poe2Overlay.Core.Api;

public sealed class CoreSettings
{
    [Menu("Menu key", "Shows or hides this window. While it is open you can click it; otherwise the overlay is click-through.")]
    public HotkeyNode MenuKey { get; set; } = new(Keys.Insert);

    [Menu("Overlay FPS limit", "How often the overlay is redrawn. Lower it if the game lags. Ignored with --gdi.")]
    public RangeNode<int> OverlayFps { get; set; } = new(120, 30, 240);

    [Menu("Keep GUI visible unfocused", "Keep this settings window visible even when the game is not in focus.")]
    public ToggleNode KeepGuiOnTop { get; set; } = new(false);

    [Menu("Keep plugins visible unfocused", "Keep plugin overlays and on-screen drawings visible even when the game is not in focus.")]
    public ToggleNode KeepPluginsOnTop { get; set; } = new(false);

    [Menu("Auto-reload plugins", "Watch the plugins/ folder and automatically reload plugins when a DLL changes.")]
    public ToggleNode AutoReloadPlugins { get; set; } = new(false);

    [Menu("Close when the game closes", "Also applies when the game crashes. When off, the program stays open until you close its console window.")]
    public ToggleNode CloseWithGame { get; set; } = new(true);

    [Menu("Scale panels with the game window", "Panels keep the same share of the window as at the reference size.")]
    public ToggleNode ScalePanels { get; set; } = new(true);

    [Menu("Scale this window with the game window", "Resizes this window and its text along with the game window.")]
    public ToggleNode ScaleMenu { get; set; } = new(true);

    [Menu("Reference width", "Window width your panel settings were made for. 0 takes the monitor's width.")]
    public RangeNode<int> ReferenceWidth { get; set; } = new(0, 0, 7680);

    [Menu("Reference height", "Window height your panel settings were made for. 0 takes the monitor's height.")]
    public RangeNode<int> ReferenceHeight { get; set; } = new(0, 0, 4320);

    // Remembered window state. Plain properties are saved but not drawn in the menu.
    public string SelectedTab { get; set; } = ""; // plugin name, or empty for the Settings tab
    public float WindowX { get; set; } = 60;
    public float WindowY { get; set; } = 60;
    public float WindowWidth { get; set; } = 720;
    public float WindowHeight { get; set; } = 520;
}

/// <summary>Thread-safe ring buffer of recent log lines for display in the overlay Diagnostics tab.</summary>
public sealed class LogBuffer
{
    private readonly string[] _entries;
    private readonly object _gate = new();
    private int _next;
    private int _count;

    public LogBuffer(int capacity = 200)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _entries = new string[capacity];
    }

    public void Add(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        lock (_gate)
        {
            _entries[_next] = line;
            _next = (_next + 1) % _entries.Length;
            if (_count < _entries.Length) _count++;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            Array.Clear(_entries, 0, _entries.Length);
            _next = 0;
            _count = 0;
        }
    }

    public string[] Snapshot()
    {
        lock (_gate)
        {
            var result = new string[_count];
            var start = (_next - _count + _entries.Length) % _entries.Length;
            for (var i = 0; i < _count; i++)
                result[i] = _entries[(start + i) % _entries.Length];
            return result;
        }
    }
}

/// <summary>Optional diagnostics hooks surfaced in <see cref="OverlayMenu"/>'s Diagnostics tab.</summary>
public sealed class OverlayDiagnosticsContext
{
    public LogBuffer? Logs { get; init; }
    public Func<string>? StatusText { get; init; }
    public Action? ReloadOffsets { get; init; }
    public Action? ReloadPlugins { get; init; }
    public Func<string>? CoreTimings { get; init; }
    public Action? ResetCoreTimings { get; init; }
}

/// <summary>Draws one ImGui window with a section per plugin that implements <see cref="ISettingsPlugin"/>.</summary>
public sealed class OverlayMenu
{
    private const string DiagnosticsTabId = "__diagnostics__";

    private readonly Func<IReadOnlyList<IPlugin>> _plugins;
    private readonly PluginLoader? _pluginLoader;
    private readonly OverlayDiagnosticsContext? _diagnostics;
    private readonly string _corePath;
    private readonly Action<string> _log;
    private readonly CoreSettings _core;
    private readonly Dictionary<string, string> _lastSettingsErrors = new(StringComparer.Ordinal);
    private string _pluginFilter = "";
    private string _logFilter = "";
    private bool _open;

    public OverlayMenu(Func<IReadOnlyList<IPlugin>> plugins, string dataDirectory, Action<string> log)
        : this(plugins, dataDirectory, log, pluginLoader: null, diagnostics: null)
    {
    }

    public OverlayMenu(Func<IReadOnlyList<IPlugin>> plugins, string dataDirectory, Action<string> log, PluginLoader? pluginLoader)
        : this(plugins, dataDirectory, log, pluginLoader, diagnostics: null)
    {
    }

    public OverlayMenu(
        Func<IReadOnlyList<IPlugin>> plugins,
        string dataDirectory,
        Action<string> log,
        PluginLoader? pluginLoader,
        OverlayDiagnosticsContext? diagnostics)
    {
        _plugins = plugins;
        _pluginLoader = pluginLoader;
        _diagnostics = diagnostics;
        _log = log;
        _corePath = Path.Combine(dataDirectory, "settings", "Core.json");
        _core = SettingsStore.Load<CoreSettings>(_corePath, log);
    }

    public bool IsOpen => _open;

    /// <summary>The saved overlay frame-rate limit; the Host applies it, also while the menu is closed.</summary>
    public int OverlayFps => _core.OverlayFps.Value;

    /// <summary>Called by the Host before plugins draw. A reference size of 0 is filled in from the game's monitor.</summary>
    public void ApplyPanelScale((int Width, int Height)? monitor, System.Numerics.Vector2 window)
    {
        HudScale.NewFrame(window);
        if (monitor is { } size)
        {
            if (_core.ReferenceWidth.Value <= 0) _core.ReferenceWidth.Value = size.Width;
            if (_core.ReferenceHeight.Value <= 0) _core.ReferenceHeight.Value = size.Height;
        }
        HudScale.Enabled = _core.ScalePanels.Value;
        HudScale.MenuEnabled = _core.ScaleMenu.Value;
        HudScale.Reference = new System.Numerics.Vector2(_core.ReferenceWidth.Value, _core.ReferenceHeight.Value);
    }

    public bool KeepGuiOnTop => _core.KeepGuiOnTop.Value;
    public bool KeepPluginsOnTop => _core.KeepPluginsOnTop.Value;
    public bool AutoReloadPlugins => _core.AutoReloadPlugins.Value;
    public bool CloseWithGame => _core.CloseWithGame.Value;

    /// <summary>Handles the menu toggle hotkey when the UI itself is not being drawn.</summary>
    public void PollHotkey()
    {
        if (_core.MenuKey.PressedOnce())
        {
            _open = !_open;
            if (!_open) SaveAll();
        }
    }

    private const float MinMenuScale = 0.5f; // smaller text cannot be read
    private float _menuScale = 1f;
    private Vector2 _menuRatio, _menuPosition, _menuSize;

    /// <summary>Call once per frame from the overlay's UI thread, after the plugins have drawn.</summary>
    public void Draw()
    {
        PollHotkey();
        if (!_open) return;

        var ratio = _core.ScaleMenu.Value ? HudScale.WindowRatio(ImGui.GetIO().DisplaySize) : Vector2.One;
        _menuScale = Math.Max(MinMenuScale, ratio.Y);

        using var scope = ImGuiScale.Push(_menuScale);
        DrawWindow(ratio);
    }

    private void DrawWindow(Vector2 ratio)
    {
        // Saved values are in reference pixels. They are applied at start-up and when the scale changes; in between
        // the user moves and resizes the window freely.
        var apply = ratio != _menuRatio;
        _menuRatio = ratio;
        if (apply)
        {
            ImGui.SetNextWindowPos(new Vector2(_core.WindowX, _core.WindowY) * ratio);
            ImGui.SetNextWindowSize(new Vector2(_core.WindowWidth, _core.WindowHeight) * _menuScale);
        }
        var open = true;
        if (ImGui.Begin("Poe2Overlay", ref open))
        {
            var position = ImGui.GetWindowPos();
            var size = ImGui.GetWindowSize();
            // Only what the user changed is saved, so that rounding cannot creep in with each rescale.
            if (!apply && position != _menuPosition) (_core.WindowX, _core.WindowY) = (position.X / ratio.X, position.Y / ratio.Y);
            if (!apply && size != _menuSize) (_core.WindowWidth, _core.WindowHeight) = (size.X / _menuScale, size.Y / _menuScale);
            (_menuPosition, _menuSize) = (position, size);

            var settingsPlugins = _plugins().OfType<ISettingsPlugin>().ToList();
            var showDiagnostics = _pluginLoader is not null && string.Equals(_core.SelectedTab, DiagnosticsTabId, StringComparison.Ordinal);
            // A saved tab whose plugin is missing shows Settings, but is kept for when the plugin returns.
            var activePlugin = showDiagnostics
                ? null
                : settingsPlugins.FirstOrDefault(p => string.Equals(p.Name, _core.SelectedTab, StringComparison.Ordinal));

            // Left sidebar: Settings tab, optional Diagnostics tab, separator, search filter, then plugin tabs.
            if (ImGui.BeginChild("##sidebar", new Vector2(180 * _menuScale, 0), ImGuiChildFlags.Borders))
            {
                if (ImGui.Selectable("Settings##tab_core", !showDiagnostics && activePlugin is null))
                    _core.SelectedTab = "";

                if (_pluginLoader is not null)
                {
                    var disabledCount = _plugins().Count(p => _pluginLoader.IsDisabled(p));
                    var diagLabel = disabledCount > 0 ? $"Diagnostics ({disabledCount}!)##tab_diag" : "Diagnostics##tab_diag";
                    if (disabledCount > 0) ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.45f, 0.45f, 1f));
                    if (ImGui.Selectable(diagLabel, showDiagnostics))
                        _core.SelectedTab = DiagnosticsTabId;
                    if (disabledCount > 0) ImGui.PopStyleColor();
                }

                if (settingsPlugins.Count > 0)
                {
                    ImGui.Spacing();
                    ImGui.Separator();
                    ImGui.Spacing();

                    if (settingsPlugins.Count >= 4)
                    {
                        ImGui.SetNextItemWidth(-1);
                        ImGui.InputTextWithHint("##plugin_filter", "Filter plugins...", ref _pluginFilter, 64);
                        ImGui.Spacing();
                    }

                    foreach (var sp in settingsPlugins)
                    {
                        if (!string.IsNullOrWhiteSpace(_pluginFilter) &&
                            !sp.Name.Contains(_pluginFilter, StringComparison.OrdinalIgnoreCase))
                            continue;

                        var selected = string.Equals(_core.SelectedTab, sp.Name, StringComparison.Ordinal);
                        var isDisabled = sp is IPlugin pluginRef && _pluginLoader?.IsDisabled(pluginRef) == true;
                        if (isDisabled) ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.45f, 0.45f, 1f));
                        if (ImGui.Selectable($"{sp.Name}##tab_{sp.Name}", selected))
                            _core.SelectedTab = sp.Name;
                        if (isDisabled) ImGui.PopStyleColor();
                    }
                }
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // Right pane: active tab's settings.
            if (ImGui.BeginChild("##content", Vector2.Zero, ImGuiChildFlags.Borders))
            {
                if (showDiagnostics && _pluginLoader is not null)
                {
                    DrawDiagnostics(_pluginLoader);
                }
                else if (activePlugin is null)
                {
                    ImGui.TextUnformatted("Settings");
                    ImGui.Separator();
                    ImGui.Spacing();
                    ImGui.PushID("core");
                    SettingsUi.Draw(_core);
                    ImGui.Spacing();
                    ImGui.TextDisabled(HudScale.Status);
                    ImGui.TextDisabled($"Overlay is running at {ImGui.GetIO().Framerate:0} FPS");
                    ImGui.PopID();
                }
                else
                {
                    ImGui.TextUnformatted(activePlugin.Name);
                    ImGui.Separator();
                    ImGui.Spacing();
                    ImGui.PushID(activePlugin.Name);
                    try
                    {
                        activePlugin.DrawSettings();
                        _lastSettingsErrors.Remove(activePlugin.Name);
                    }
                    catch (Exception ex)
                    {
                        var message = $"{ex.GetType().Name}: {ex.Message}";
                        if (!_lastSettingsErrors.TryGetValue(activePlugin.Name, out var prev) || prev != message)
                        {
                            _lastSettingsErrors[activePlugin.Name] = message;
                            _log($"[menu] {activePlugin.Name}.DrawSettings threw: {message}");
                        }
                        ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), $"Settings error: {ex.Message}");
                    }
                    ImGui.PopID();
                }
            }
            ImGui.EndChild();
        }
        ImGui.End();

        if (!open) { _open = false; SaveAll(); }
    }

    private void DrawDiagnostics(PluginLoader loader)
    {
        var plugins = _plugins().ToArray();
        var snapshots = plugins.Select(p => (Plugin: p, Diag: loader.GetDiagnostics(p))).ToArray();
        var disabledCount = snapshots.Count(s => s.Diag.IsDisabled);
        var totalFaults = snapshots.Sum(s => s.Diag.TotalFaults);

        ImGui.TextUnformatted("Diagnostics");
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextUnformatted($"Overlay FPS: {ImGui.GetIO().Framerate:0.0} (limit {_core.OverlayFps.Value})");
        if (_diagnostics?.StatusText is { } statusFn)
        {
            var status = statusFn();
            if (!string.IsNullOrWhiteSpace(status))
                ImGui.TextDisabled(status);
        }
        if (_diagnostics?.CoreTimings is { } timingsFn)
            ImGui.TextUnformatted(timingsFn());
        if (_diagnostics?.ReloadOffsets is { } reloadFn)
        {
            if (ImGui.SmallButton("Reload offsets"))
            {
                try { reloadFn(); }
                catch (Exception ex) { _log($"[menu] reload offsets failed: {ex.Message}"); }
            }
            ImGui.SameLine();
        }
        if (_diagnostics?.ReloadPlugins is { } reloadPluginsFn)
        {
            if (ImGui.SmallButton("Reload plugins"))
            {
                try { reloadPluginsFn(); }
                catch (Exception ex) { _log($"[menu] reload plugins failed: {ex.Message}"); }
            }
            ImGui.SameLine();
        }
        if (ImGui.SmallButton("Reset timings"))
        {
            loader.ResetTimings();
            _diagnostics?.ResetCoreTimings?.Invoke();
        }
        ImGui.SameLine();
        var autoReload = _core.AutoReloadPlugins.Value;
        if (ImGui.Checkbox("Auto-reload", ref autoReload))
            _core.AutoReloadPlugins.Value = autoReload;

        ImGui.TextUnformatted($"Plugins: {plugins.Length} loaded, {disabledCount} disabled, {totalFaults} total faults");
        if (disabledCount > 0 || snapshots.Any(s => s.Diag.ConsecutiveFaults > 0))
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Reset all faults"))
                loader.ResetAllFaults();
        }

        ImGui.Spacing();
        if (plugins.Length == 0)
        {
            ImGui.TextDisabled("No plugins loaded.");
        }
        else
        {
            var tableHeight = _diagnostics?.Logs is not null ? ImGui.GetContentRegionAvail().Y * 0.55f : 0f;
            var flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollY;
            if (ImGui.BeginTable("##plugin_diag_table", 6, flags, new Vector2(0, tableHeight)))
            {
                ImGui.TableSetupColumn("Plugin", ImGuiTableColumnFlags.WidthFixed, 130 * _menuScale);
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, 68 * _menuScale);
                ImGui.TableSetupColumn("Tick (ms)", ImGuiTableColumnFlags.WidthFixed, 92 * _menuScale);
                ImGui.TableSetupColumn("Render (ms)", ImGuiTableColumnFlags.WidthFixed, 96 * _menuScale);
                ImGui.TableSetupColumn("Faults", ImGuiTableColumnFlags.WidthFixed, 68 * _menuScale);
                ImGui.TableSetupColumn("Last Error / Actions", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableHeadersRow();

                foreach (var (plugin, d) in snapshots)
                {
                    ImGui.TableNextRow();
                    ImGui.PushID(plugin.Name);

                    ImGui.TableSetColumnIndex(0);
                    var meta = PluginLoader.GetMetadata(plugin);
                    ImGui.TextUnformatted(plugin.Name);
                    if (meta is not null && ImGui.IsItemHovered())
                        ImGui.SetTooltip($"{plugin.Name} v{meta.Version} by {meta.Author}\nAPI: {meta.ApiKind}\nCaps: {meta.Capabilities}\nTicks: {d.TickCount}  Renders: {d.RenderCount}");

                    ImGui.TableSetColumnIndex(1);
                    if (d.IsDisabled)
                        ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), "DISABLED");
                    else
                        ImGui.TextColored(new Vector4(0.45f, 0.9f, 0.55f, 1f), "Active");

                    ImGui.TableSetColumnIndex(2);
                    ImGui.TextUnformatted($"{d.LastTickMs:0.00} / {d.MaxTickMs:0.00}");

                    ImGui.TableSetColumnIndex(3);
                    ImGui.TextUnformatted($"{d.LastRenderMs:0.00} / {d.MaxRenderMs:0.00}");

                    ImGui.TableSetColumnIndex(4);
                    if (d.TotalFaults > 0)
                        ImGui.TextColored(new Vector4(1f, 0.75f, 0.35f, 1f), $"{d.TotalFaults} ({d.ConsecutiveFaults})");
                    else
                        ImGui.TextUnformatted("0");

                    ImGui.TableSetColumnIndex(5);
                    if (d.IsDisabled || d.ConsecutiveFaults > 0)
                    {
                        if (ImGui.SmallButton("Reset"))
                            loader.ResetFaults(plugin);
                        if (!string.IsNullOrEmpty(d.LastError))
                        {
                            ImGui.SameLine();
                            ImGui.TextDisabled($"[{d.LastErrorPhase}] {d.LastError}");
                        }
                    }
                    else if (!string.IsNullOrEmpty(d.LastError))
                    {
                        ImGui.TextDisabled($"[{d.LastErrorPhase}] {d.LastError}");
                    }
                    else
                    {
                        ImGui.TextDisabled("-");
                    }

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }

        if (_diagnostics?.Logs is { } logBuffer)
        {
            ImGui.Spacing();
            ImGui.Separator();
            var lines = logBuffer.Snapshot();
            var filtered = string.IsNullOrWhiteSpace(_logFilter)
                ? lines
                : lines.Where(l => l.Contains(_logFilter, StringComparison.OrdinalIgnoreCase)).ToArray();

            ImGui.TextUnformatted($"Recent Logs ({filtered.Length})");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(160 * _menuScale);
            ImGui.InputTextWithHint("##log_filter", "Filter logs...", ref _logFilter, 64);
            ImGui.SameLine();
            if (ImGui.SmallButton("Copy logs"))
                ImGui.SetClipboardText(string.Join(Environment.NewLine, filtered));
            ImGui.SameLine();
            if (ImGui.SmallButton("Clear logs"))
                logBuffer.Clear();

            if (ImGui.BeginChild("##diag_logs", Vector2.Zero, ImGuiChildFlags.Borders, ImGuiWindowFlags.HorizontalScrollbar))
            {
                if (filtered.Length == 0)
                {
                    ImGui.TextDisabled(lines.Length == 0 ? "(no log entries yet)" : "(no matching log entries)");
                }
                else
                {
                    foreach (var line in filtered)
                        ImGui.TextUnformatted(line);
                    if (ImGui.GetScrollY() >= ImGui.GetScrollMaxY())
                        ImGui.SetScrollHereY(1.0f);
                }
            }
            ImGui.EndChild();
        }
    }

    public void SaveAll()
    {
        SettingsStore.Save(_core, _corePath, _log);
        foreach (var plugin in _plugins().ToArray())
            if (plugin is ISettingsPlugin sp)
                try { sp.SaveSettings(); } catch (Exception ex) { _log($"[menu] saving {sp.Name} failed: {ex.Message}"); }
    }
}

/// <summary>Draws every setting node of a settings object with the matching ImGui widget.</summary>
public static class SettingsUi
{
    private static ISettingNode? _capturing; // the hotkey node waiting for a key press

    public static void Draw(object settings)
    {
        foreach (var p in SettingsStore.Properties(settings.GetType()))
        {
            if (!ShouldDisplay(settings, p)) continue;

            var value = p.GetValue(settings);
            var menu = p.GetCustomAttribute<MenuAttribute>();
            var label = menu?.Name ?? Humanize(p.Name);

            if (value is ISettingNode node)
            {
                DrawNode(node, label, p.Name, menu?.Tooltip);
                continue;
            }

            if (value is not null && SettingsStore.GetSubmenuAttribute(p) is { } submenu)
            {
                if (submenu.EnableMethod is { Length: > 0 } enableName && !EvaluateBool(value, enableName))
                    continue;

                var flags = submenu.CollapsedByDefault ? ImGuiTreeNodeFlags.None : ImGuiTreeNodeFlags.DefaultOpen;
                var open = ImGui.TreeNodeEx(label + "##" + p.Name, flags);
                if (menu?.Tooltip is not null && ImGui.IsItemHovered()) ImGui.SetTooltip(menu.Tooltip);
                if (open)
                {
                    ImGui.PushID(p.Name);
                    Draw(value);
                    ImGui.PopID();
                    ImGui.TreePop();
                }
            }
        }
    }

    private static bool ShouldDisplay(object settings, PropertyInfo property)
    {
        var attr = property.GetCustomAttribute<ConditionalDisplayAttribute>();
        if (attr is null || string.IsNullOrWhiteSpace(attr.ConditionMethodName)) return true;
        return EvaluateBool(settings, attr.ConditionMethodName) == attr.ComparisonValue;
    }

    private static bool EvaluateBool(object target, string memberName)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        try
        {
            var type = target.GetType();
            if (type.GetMethod(memberName, flags, null, Type.EmptyTypes, null) is { ReturnType: var rt } method && rt == typeof(bool))
                return (bool)method.Invoke(target, null)!;

            if (type.GetProperty(memberName, flags) is { CanRead: true } prop)
            {
                var propVal = prop.GetValue(target);
                if (propVal is bool b) return b;
                if (propVal is ToggleNode t) return t.Value;
            }
        }
        catch
        {
            // Fail open so a bad condition never permanently hides settings.
        }
        return true;
    }

    private static void DrawNode(ISettingNode node, string label, string id, string? tooltip)
    {
        var imguiLabel = label + "##" + id;
        switch (node)
        {
            case ToggleNode t:
                { var v = t.Value; if (ImGui.Checkbox(imguiLabel, ref v)) t.Value = v; break; }
            case RangeNode<int> ri:
                { var v = ri.Value; if (ImGui.SliderInt(imguiLabel, ref v, ri.Min, ri.Max)) ri.Value = v; break; }
            case RangeNode<float> rf:
                { var v = rf.Value; if (ImGui.SliderFloat(imguiLabel, ref v, rf.Min, rf.Max)) rf.Value = v; break; }
            case ColorNode c:
                {
                    var col = c.Value;
                    var v = new Vector4(col.R / 255f, col.G / 255f, col.B / 255f, col.A / 255f);
                    if (ImGui.ColorEdit4(imguiLabel, ref v))
                        c.Value = Color.FromArgb((int)(v.W * 255f + 0.5f), (int)(v.X * 255f + 0.5f), (int)(v.Y * 255f + 0.5f), (int)(v.Z * 255f + 0.5f));
                    break;
                }
            case HotkeyNode h:
                {
                    ImGui.TextUnformatted(label);
                    ImGui.SameLine();
                    var capturing = ReferenceEquals(_capturing, h);
                    if (ImGui.Button((capturing ? "Press a key (Esc cancels)" : h.Value.ToString()) + "##" + id)) _capturing = h;
                    if (capturing)
                    {
                        var key = Input.FirstPressedKey();
                        if (key != Keys.None) { if (key != Keys.Escape) h.Value = key; _capturing = null; }
                    }
                    break;
                }
            case TextNode tx:
                { var v = tx.Value ?? ""; if (ImGui.InputText(imguiLabel, ref v, 256)) tx.Value = v; break; }
            case ListNode l when l.Values.Count > 0:
                {
                    var index = Math.Max(0, l.Values.IndexOf(l.Value));
                    if (ImGui.Combo(imguiLabel, ref index, l.Values.ToArray(), l.Values.Count)) l.Value = l.Values[index];
                    break;
                }
            case ButtonNode b:
                if (ImGui.Button(imguiLabel)) b.Press();
                break;
            default:
                ImGui.TextDisabled(label);
                break;
        }
        if (tooltip is not null && ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
    }

    private static string Humanize(string name)
    {
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1])) sb.Append(' ');
            sb.Append(i > 0 && sb.Length > 0 && sb[^1] == ' ' ? char.ToLowerInvariant(name[i]) : name[i]);
        }
        return sb.ToString();
    }
}
