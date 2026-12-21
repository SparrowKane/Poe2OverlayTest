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
}

/// <summary>Draws one ImGui window with a section per plugin that implements <see cref="ISettingsPlugin"/>.</summary>
public sealed class OverlayMenu
{
    private readonly Func<IReadOnlyList<IPlugin>> _plugins;
    private readonly string _corePath;
    private readonly Action<string> _log;
    private readonly CoreSettings _core;
    private bool _open;

    public OverlayMenu(Func<IReadOnlyList<IPlugin>> plugins, string dataDirectory, Action<string> log)
    {
        _plugins = plugins;
        _log = log;
        _corePath = Path.Combine(dataDirectory, "settings", "Core.json");
        _core = SettingsStore.Load<CoreSettings>(_corePath, log);
    }

    public bool IsOpen => _open;

    /// <summary>The saved overlay frame-rate limit; the Host applies it, also while the menu is closed.</summary>
    public int OverlayFps => _core.OverlayFps.Value;

    public bool KeepGuiOnTop => _core.KeepGuiOnTop.Value;
    public bool KeepPluginsOnTop => _core.KeepPluginsOnTop.Value;

    /// <summary>Handles the menu toggle hotkey when the UI itself is not being drawn.</summary>
    public void PollHotkey()
    {
        if (_core.MenuKey.PressedOnce())
        {
            _open = !_open;
            if (!_open) SaveAll();
        }
    }

    /// <summary>Call once per frame from the overlay's UI thread, after the plugins have drawn.</summary>
    public void Draw()
    {
        PollHotkey();
        if (!_open) return;

        ImGui.SetNextWindowPos(new Vector2(60, 60), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new Vector2(480, 520), ImGuiCond.FirstUseEver);
        var open = true;
        if (ImGui.Begin("Poe2Overlay", ref open))
        {
            if (ImGui.CollapsingHeader("Settings", ImGuiTreeNodeFlags.DefaultOpen))
            {
                ImGui.PushID("core");
                SettingsUi.Draw(_core);
                ImGui.TextDisabled($"Overlay is running at {ImGui.GetIO().Framerate:0} FPS");
                ImGui.PopID();
            }
            foreach (var plugin in _plugins())
            {
                if (plugin is not ISettingsPlugin sp) continue;
                if (!ImGui.CollapsingHeader(sp.Name)) continue;
                ImGui.PushID(sp.Name);
                try { sp.DrawSettings(); }
                catch (Exception ex) { ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), $"Settings error: {ex.Message}"); }
                ImGui.PopID();
            }
        }
        ImGui.End();

        if (!open) { _open = false; SaveAll(); }
    }

    public void SaveAll()
    {
        SettingsStore.Save(_core, _corePath, _log);
        foreach (var plugin in _plugins())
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
