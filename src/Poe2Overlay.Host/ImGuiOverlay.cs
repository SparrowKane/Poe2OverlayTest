using System.Drawing;
using System.Numerics;
using System.Runtime.InteropServices;
using ClickableTransparentOverlay;
using ImGuiNET;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Memory;
using Poe2Overlay.Core.Plugins;

namespace Poe2Overlay.Host;

/// <summary>
/// ImGui/DirectX 11 overlay (via ClickableTransparentOverlay). Implements the same <see cref="IOverlayCanvas"/> the
/// GDI window did, so existing plugins such as BuffList keep working unchanged. Unlike the GDI window it supports
/// real alpha, text measurement, and (in later phases) ImGui windows for plugin settings.
/// Draw calls from plugins go to ImGui's background draw list, so any ImGui windows stay on top of them.
/// </summary>
public sealed class ImGuiOverlay : Overlay, IOverlayCanvas
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint processId);

    private readonly Func<IntPtr> _gameWindow;
    private readonly Action<IOverlayCanvas> _render;
    private readonly Action? _drawUi;
    private readonly Func<bool>? _uiOpen;
    private readonly Func<int> _fpsLimit;
    private readonly Func<bool> _keepGuiOnTop;
    private readonly Func<bool> _keepPluginsOnTop;
    private ImDrawListPtr _drawList;
    private Point _lastPosition;
    private Size _lastSize;
    private string? _lastRenderFault;
    private const int NormalFontSize = 13; // the library's built-in font
    private int _fontSize = NormalFontSize;

    /// <param name="drawUi">Draws ImGui windows (the settings menu) after the plugins have drawn.</param>
    /// <param name="uiOpen">True while an ImGui window is open. Clicking it moves focus to this process, which must not hide the overlay.</param>
    public ImGuiOverlay(
        Func<IntPtr> gameWindow,
        Action<IOverlayCanvas> render,
        Action? drawUi = null,
        Func<bool>? uiOpen = null,
        Func<int>? fpsLimit = null,
        Func<bool>? keepGuiOnTop = null,
        Func<bool>? keepPluginsOnTop = null,
        Action? pollHotkey = null)
        : base("Poe2Overlay", true, 1920, 1080)
    {
        _fpsLimit = fpsLimit ?? (() => 120);
        _keepGuiOnTop = keepGuiOnTop ?? (() => false);
        _keepPluginsOnTop = keepPluginsOnTop ?? (() => false);
        _ = pollHotkey; // retained on constructor for source compatibility
        FPSLimit = _fpsLimit(); // the library's default is 60
        _gameWindow = gameWindow;
        _render = render;
        _drawUi = drawUi;
        _uiOpen = uiOpen;
    }

    /// <summary>Called by the library once per frame, on its render thread.</summary>
    protected override void Render()
    {
        Input.BeginFrame();
        var wanted = _fpsLimit();
        // Each non-zero set requests a finer Windows timer, so release the old request (0) before making a new one.
        if (wanted != FPSLimit) { FPSLimit = 0; FPSLimit = wanted; }
        FitFont();
        var handle = _gameWindow();
        FollowGameWindow(handle);

        var normalActive = IsGameForeground(handle) || (_uiOpen?.Invoke() == true && IsOwnProcessForeground());
        var keepGui = _keepGuiOnTop();
        var showPlugins = normalActive || _keepPluginsOnTop();
        var showUi = normalActive || keepGui;

        // Drawing nothing leaves the window fully transparent, which is how the overlay hides while the game is in the background.
        if (!showPlugins && !showUi)
            return;

        _drawList = ImGui.GetBackgroundDrawList();
        if (showPlugins)
        {
            try { _render(this); _lastRenderFault = null; }
            catch (Exception ex) { LogRenderFault("render", ex); }
        }
        if (showUi)
        {
            try { _drawUi?.Invoke(); }
            catch (Exception ex) { LogRenderFault("ui", ex); }
        }
    }

    /// <summary>
    /// Loads the font at the size text is being drawn at, so scaled text stays sharp. The built-in font is a bitmap
    /// that only looks right at its own size, so other sizes use Consolas; without it the built-in font is stretched.
    /// </summary>
    private void FitFont()
    {
        var wanted = Math.Clamp((int)MathF.Round(NormalFontSize * HudScale.TextScale), 8, 64);
        if (wanted != _fontSize)
        {
            _fontSize = wanted;
            var consolas = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "consola.ttf");
            if (wanted == NormalFontSize || !ReplaceFont(consolas, wanted, FontGlyphRangeType.English)) ReplaceFont();
        }
        // Sizes in code stay in normal units whatever size the font was loaded at.
        ImGui.GetIO().FontGlobalScale = NormalFontSize / ImGui.GetFont().FontSize;
    }

    private void LogRenderFault(string phase, Exception ex)
    {
        var fault = $"{phase}: {ex.GetType().Name}: {ex.Message}";
        if (fault == _lastRenderFault) return;
        _lastRenderFault = fault;
        Console.WriteLine($"[overlay] {fault}");
    }

    private void FollowGameWindow(IntPtr handle)
    {
        if (GameProcess.GetClientArea(handle) is not { } area) return;
        var position = new Point(area.X, area.Y);
        var size = new Size(area.Width, area.Height);

        // Only touch the window when the game window actually moved or resized.
        if (position != _lastPosition) { Position = position; _lastPosition = position; }
        if (size != _lastSize) { Size = size; _lastSize = size; }
    }

    /// <summary>True while a window of this process has focus, which happens after the menu is clicked.</summary>
    private static bool IsOwnProcessForeground()
    {
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;
        GetWindowThreadProcessId(foreground, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    /// <summary>True while the game's window (or another window of the game's process) is the foreground window.</summary>
    private static bool IsGameForeground(IntPtr gameWindow)
    {
        if (gameWindow == IntPtr.Zero) return false;
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;
        if (foreground == gameWindow) return true;

        GetWindowThreadProcessId(gameWindow, out var gameProcess);
        GetWindowThreadProcessId(foreground, out var foregroundProcess);
        return gameProcess != 0 && gameProcess == foregroundProcess;
    }

    /// <summary>Plugins use 0xAARRGGBB; ImGui packs colors as 0xAABBGGRR, so red and blue swap places.</summary>
    private static uint ToImGuiColor(uint argb) =>
        (argb & 0xFF00FF00u) | ((argb & 0x000000FFu) << 16) | ((argb >> 16) & 0x000000FFu);

    // ---- IOverlayCanvas ----------------------------------------------------------------------------------------

    public void Text(float x, float y, string text, uint colorArgb = 0xFFFFFFFF) =>
        _drawList.AddText(new Vector2(x, y), ToImGuiColor(colorArgb), text);

    public void TextScaled(float x, float y, string text, uint colorArgb, float scale) =>
        _drawList.AddText(ImGui.GetFont(), NormalFontSize * scale, new Vector2(x, y), ToImGuiColor(colorArgb), text);

    public void Rect(float x, float y, float w, float h, uint colorArgb, bool filled = false)
    {
        var min = new Vector2(x, y);
        var max = new Vector2(x + w, y + h);
        if (filled) _drawList.AddRectFilled(min, max, ToImGuiColor(colorArgb));
        else _drawList.AddRect(min, max, ToImGuiColor(colorArgb));
    }

    public void Line(float x1, float y1, float x2, float y2, uint colorArgb, float thickness = 1f) =>
        _drawList.AddLine(new Vector2(x1, y1), new Vector2(x2, y2), ToImGuiColor(colorArgb), thickness);

    public Vector2 MeasureText(string text) => ImGui.CalcTextSize(text);
    public Vector2 ScreenSize => ImGui.GetIO().DisplaySize;
    public bool SupportsImGui => true;
}
