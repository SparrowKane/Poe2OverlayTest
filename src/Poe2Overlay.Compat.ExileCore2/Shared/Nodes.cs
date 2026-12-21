using System.Drawing;
using Poe2Overlay.Core.Api;

// ExileCore2's setting node types. Each derives from the Poe2Overlay.Core node of the same name, so the Core settings menu,
// saving and loading handle them without knowing about this layer. Implicit conversions (node -> bool / value) come from the base classes.
namespace ExileCore2.Shared.Nodes;

public class ToggleNode : Poe2Overlay.Core.Api.ToggleNode
{
    public ToggleNode(bool value = false) : base(value) { }
}

public class RangeNode<T> : Poe2Overlay.Core.Api.RangeNode<T> where T : struct, IComparable<T>
{
    public RangeNode(T value, T min, T max) : base(value, min, max) { }
}

public class ColorNode : Poe2Overlay.Core.Api.ColorNode
{
    public ColorNode(Color value) : base(value) { }
}

public class HotkeyNode : Poe2Overlay.Core.Api.HotkeyNode
{
    public HotkeyNode(Keys value = Keys.None) : base(value) { }
}

public class TextNode : Poe2Overlay.Core.Api.TextNode
{
    public TextNode(string value = "") : base(value) { }
}

public class ListNode : Poe2Overlay.Core.Api.ListNode
{
    public ListNode(string value = "") : base(value) { }
}

public class ButtonNode : Poe2Overlay.Core.Api.ButtonNode
{
}
