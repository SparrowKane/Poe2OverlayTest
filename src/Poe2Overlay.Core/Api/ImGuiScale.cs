using System.Numerics;
using ImGuiNET;

namespace Poe2Overlay.Core.Api;

/// <summary>Scales ImGui text and spacing for everything built until the returned object is disposed.</summary>
public static class ImGuiScale
{
    public static IDisposable Push(float scale) => new Scope(scale);

    private sealed class Scope : IDisposable
    {
        private readonly float _fontScale;
        private const int Variables = 9;

        public Scope(float scale)
        {
            // The font scale only takes effect when a font is pushed, and again when it is popped.
            var io = ImGui.GetIO();
            _fontScale = io.FontGlobalScale;
            io.FontGlobalScale = _fontScale * scale;
            ImGui.PushFont(ImGui.GetFont());

            var style = ImGui.GetStyle();
            Push(ImGuiStyleVar.WindowPadding, style.WindowPadding * scale);
            Push(ImGuiStyleVar.WindowMinSize, style.WindowMinSize * scale);
            Push(ImGuiStyleVar.FramePadding, style.FramePadding * scale);
            Push(ImGuiStyleVar.ItemSpacing, style.ItemSpacing * scale);
            Push(ImGuiStyleVar.ItemInnerSpacing, style.ItemInnerSpacing * scale);
            Push(ImGuiStyleVar.CellPadding, style.CellPadding * scale);
            ImGui.PushStyleVar(ImGuiStyleVar.IndentSpacing, style.IndentSpacing * scale);
            ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, style.ScrollbarSize * scale);
            ImGui.PushStyleVar(ImGuiStyleVar.GrabMinSize, style.GrabMinSize * scale);
        }

        private static void Push(ImGuiStyleVar variable, Vector2 value) => ImGui.PushStyleVar(variable, value);

        public void Dispose()
        {
            ImGui.PopStyleVar(Variables);
            ImGui.GetIO().FontGlobalScale = _fontScale;
            ImGui.PopFont();
        }
    }
}
