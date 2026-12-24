using System.Runtime.InteropServices;

namespace Poe2Overlay.Core.Api;

/// <summary>
/// Read-only keyboard/mouse-button state (GetAsyncKeyState). The Host calls <see cref="BeginFrame"/> once per
/// rendered frame, so <see cref="IsKeyPressed"/> reports a key going down exactly once per press no matter how many
/// plugins ask. Input is sent only by <c>InputControl</c>.
/// </summary>
public static class Input
{
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);

    private static readonly bool[] Current = new bool[256];
    private static readonly bool[] Previous = new bool[256];

    public static void BeginFrame()
    {
        Array.Copy(Current, Previous, 256);
        for (var vk = 1; vk < 256; vk++)
            Current[vk] = (GetAsyncKeyState(vk) & 0x8000) != 0;
    }

    public static bool IsKeyDown(Keys key) => (int)key is > 0 and < 256 && Current[(int)key];

    /// <summary>True only in the frame the key went down.</summary>
    public static bool IsKeyPressed(Keys key) => (int)key is > 0 and < 256 && Current[(int)key] && !Previous[(int)key];

    /// <summary>The first keyboard key that went down this frame (mouse buttons are ignored), or None.</summary>
    public static Keys FirstPressedKey()
    {
        for (var vk = 8; vk < 256; vk++)
            if (Current[vk] && !Previous[vk]) return (Keys)vk;
        return Keys.None;
    }
}
