using System.Drawing;
using System.Numerics;
using Poe2Overlay.Core.Game;

namespace ExileCore2.PoEMemory;

/// <summary>
/// Live ExileCore2-shaped UI element wrapper backed by <see cref="UiElementReader"/>.
/// Calls to <see cref="Children"/> and <see cref="GetChildAtIndex"/> read game memory on demand; prefer calling them from Tick.
/// </summary>
public sealed class Element
{
    private readonly UiElementReader _reader;
    private UiElementInfo? _info;

    internal Element(UiElementReader reader, nint address, UiElementInfo? snapshot = null)
    {
        _reader = reader;
        Address = address;
        _info = snapshot;
    }

    public nint Address { get; }

    private UiElementInfo? Current => _info ??= _reader.Read(Address);

    public bool IsValid => Address != 0 && Current is not null;
    public bool IsVisible => Current?.IsVisible ?? false;
    public bool IsVisibleLocal => IsVisible;
    public string StringId => Current?.StringId ?? string.Empty;
    public string Text => StringId;
    public int ChildCount => Current?.ChildCount ?? 0;
    public RectangleF GetClientRect() => Current?.Rect.ToRectangleF() ?? RectangleF.Empty;
    public RectangleF GetClientRectCache => GetClientRect();
    public Vector2 Position => Current is { } c ? new Vector2(c.Rect.X, c.Rect.Y) : Vector2.Zero;
    public Vector2 Size => Current is { } c ? new Vector2(c.Rect.Width, c.Rect.Height) : Vector2.Zero;

    public void Refresh() => _info = _reader.Read(Address);

    public Element? GetChildAtIndex(int index)
    {
        var children = _reader.ReadChildren(Address);
        if (index < 0 || index >= children.Count) return null;
        return new Element(_reader, children[index]);
    }

    public IReadOnlyList<Element> Children
    {
        get
        {
            var addrs = _reader.ReadChildren(Address);
            if (addrs.Count == 0) return Array.Empty<Element>();
            var list = new List<Element>(addrs.Count);
            foreach (var addr in addrs)
                if (addr != 0) list.Add(new Element(_reader, addr));
            return list;
        }
    }

    public Element? GetChildFromIndices(params int[] indices)
    {
        var cur = this;
        foreach (var idx in indices)
        {
            cur = cur.GetChildAtIndex(idx);
            if (cur is null) return null;
        }
        return cur;
    }

    public Element? FindChildByStringId(string stringId, int maxDepth = 4) =>
        _reader.FindChildByStringId(Address, stringId, maxDepth) is { } found
            ? new Element(_reader, found.Address, found)
            : null;
}
