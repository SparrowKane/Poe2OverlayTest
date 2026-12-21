using System.Drawing;
using System.Numerics;
using System.Runtime.InteropServices;
using GameOffsets.Objects.UiElement;
using Poe2Overlay.Core.Memory;

namespace Poe2Overlay.Core.Game;

/// <summary>A rectangle in overlay pixels (top-left origin), the same space Graphics draws in.</summary>
public readonly record struct UiRect(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;
    public float Bottom => Y + Height;
    public Vector2 Center => new(X + Width * 0.5f, Y + Height * 0.5f);
    public bool Contains(Vector2 point) => point.X >= X && point.X <= Right && point.Y >= Y && point.Y <= Bottom;
    public RectangleF ToRectangleF() => new(X, Y, Width, Height);
}

/// <param name="IsVisible">The element and all of its parents have the visible flag set.</param>
/// <param name="StringId">The element's string id from the game (often empty).</param>
/// <param name="ScaleIndex">Raw scale selector byte from the element (see <see cref="UiElementReader"/>).</param>
/// <param name="Flags">Raw flags word (visible bit 0x0B, position-modifier bit 0x0A).</param>
/// <param name="Unscaled">Position and size before the window scale is applied (base-resolution units); for diagnostics.</param>
public sealed record UiElementInfo(
    nint Address, bool IsVisible, UiRect Rect, string StringId, int ChildCount,
    byte ScaleIndex = 0, uint Flags = 0, UiRect Unscaled = default);

/// <summary>
/// Reads UI elements with GH2's <see cref="UiElementBaseOffset"/> struct. The game lays UI out for a fixed base resolution
/// (2560x1600) and scales it to the window, so the rectangle is the element's unscaled position and size times the scale
/// selected by its ScaleIndex (1 = width ratio, 2 = height ratio, otherwise width and height ratios separately).
/// Live-verified on PoE2 (1920x1080): Auto ScaleIndex aligns fullscreen panels (scaleIdx=3 -> 1920x1080),
/// MiniMap/Chat (scaleIdx=2), and LargeMap center (960, 540).
/// Read-only; safe to call from any thread, but each element costs a handful of reads.
/// </summary>
public sealed class UiElementReader
{
    private const int MaxDepth = 32;
    private const int MaxChildren = 4096;

    private static readonly int ChildrenOffset = Layout.Off<UiElementBaseOffset>(nameof(UiElementBaseOffset.ChildrensPtr), 0x10);
    private static readonly int StringIdOffset = Layout.Off<UiElementBaseOffset>(nameof(UiElementBaseOffset.StringIdPtr), 0x128);

    private readonly MemoryReader _mem;

    public UiElementReader(MemoryReader mem) => _mem = mem;

    /// <summary>Game window size in pixels; zero while there is no window.</summary>
    public Vector2 ScreenSize => _mem.GetWindowSize() ?? Vector2.Zero;

    private UiElementBaseOffset? ReadBase(nint address)
    {
        if (address == 0) return null;
        var data = _mem.Read<UiElementBaseOffset>(address);
        // A real UI element starts with a vtable pointer into the game's own module; anything else is another object
        // (or stale memory) and would produce garbage rectangles and visibility flags.
        return data.Vtable == 0 || !_mem.IsInMainModule(data.Vtable) ? null : data;
    }

    /// <summary>Reads one element. Null when the address does not look like a UI element.</summary>
    public UiElementInfo? Read(nint address) => Read(address, ScreenSize);

    public UiElementInfo? Read(nint address, Vector2 screen)
    {
        var data = ReadBase(address);
        if (data is not { } d || screen.X <= 0 || screen.Y <= 0) return null;

        var (position, visible) = Walk(d, 0);
        var scale = ScaleFor(d.ScaleIndex, screen);
        var rect = new UiRect(
            position.X * scale.X, position.Y * scale.Y,
            d.UnscaledSize.X * scale.X, d.UnscaledSize.Y * scale.Y);

        var children = d.ChildrensPtr.TotalElements(8);
        var childCount = children is < 0 or > MaxChildren ? 0 : (int)children;
        var unscaled = new UiRect(position.X, position.Y, d.UnscaledSize.X, d.UnscaledSize.Y);
        return new UiElementInfo(address, visible, rect, _mem.ReadStdWString(address + StringIdOffset, 64), childCount,
            d.ScaleIndex, d.Flags, unscaled);
    }

    /// <summary>Addresses of the element's children (empty when the list looks implausible).</summary>
    public IReadOnlyList<nint> ReadChildren(nint address)
    {
        if (address == 0) return Array.Empty<nint>();
        var list = _mem.ReadStdVector<nint>(address + ChildrenOffset, MaxChildren);
        return list.Length > MaxChildren ? Array.Empty<nint>() : list;
    }

    /// <summary>The child at <paramref name="index"/>, or null.</summary>
    public UiElementInfo? ReadChild(nint address, int index)
    {
        var children = ReadChildren(address);
        return index >= 0 && index < children.Count ? Read(children[index]) : null;
    }

    /// <summary>Follows a sequence of child indices from <paramref name="rootAddress"/> and reads the target element.</summary>
    public UiElementInfo? ReadChildByPath(nint rootAddress, params int[] indices)
    {
        var current = rootAddress;
        foreach (var idx in indices)
        {
            var children = ReadChildren(current);
            if (idx < 0 || idx >= children.Count) return null;
            current = children[idx];
            if (current == 0) return null;
        }
        return Read(current);
    }

    /// <summary>Breadth-first search for the first descendant whose <see cref="UiElementInfo.StringId"/> matches.</summary>
    public UiElementInfo? FindChildByStringId(nint rootAddress, string stringId, int maxDepth = 4)
    {
        if (rootAddress == 0 || string.IsNullOrEmpty(stringId) || maxDepth < 0) return null;
        var queue = new Queue<(nint Address, int Depth)>();
        queue.Enqueue((rootAddress, 0));
        var visited = new HashSet<nint> { rootAddress };

        while (queue.Count > 0)
        {
            var (addr, depth) = queue.Dequeue();
            var info = Read(addr);
            if (info is null) continue;
            if (info.StringId.Equals(stringId, StringComparison.OrdinalIgnoreCase)) return info;
            if (depth >= maxDepth) continue;
            foreach (var child in ReadChildren(addr))
                if (child != 0 && visited.Add(child))
                    queue.Enqueue((child, depth + 1));
        }

        return null;
    }

    // Position accumulates up the parent chain; visibility is "me and every ancestor".
    private (Vector2 Position, bool Visible) Walk(UiElementBaseOffset data, int depth)
    {
        var position = new Vector2(data.RelativePosition.X, data.RelativePosition.Y);
        if (UiElementBaseFuncs.ShouldModifyPos(data.Flags))
            position += new Vector2(data.PositionModifier.X, data.PositionModifier.Y);
        var visible = UiElementBaseFuncs.IsVisibleChecker(data.Flags);

        if (data.ParentPtr == 0 || depth >= MaxDepth) return (position, visible);
        var parent = ReadBase(data.ParentPtr);
        if (parent is not { } p) return (position, visible);

        var up = Walk(p, depth + 1);
        return (position + up.Position, visible && up.Visible);
    }

    private static Vector2 ScaleFor(byte scaleIndex, Vector2 screen)
    {
        var sx = screen.X / (float)UiElementBaseFuncs.BaseResolution.X;
        var sy = screen.Y / (float)UiElementBaseFuncs.BaseResolution.Y;
        return scaleIndex switch
        {
            1 => new Vector2(sx, sx),
            2 => new Vector2(sy, sy),
            _ => new Vector2(sx, sy),
        };
    }
}

/// <summary>Offset lookups from the GameOffsets structs, with a fallback value in case reflection on the layout fails.</summary>
internal static class Layout
{
    public static int Off<T>(string field, int fallback) where T : struct
    {
        try { return (int)Marshal.OffsetOf<T>(field); }
        catch (Exception ex) when (ex is ArgumentException or MissingFieldException or TypeLoadException) { return fallback; }
    }
}
